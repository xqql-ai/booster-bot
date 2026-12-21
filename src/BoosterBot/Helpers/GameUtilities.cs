using BoosterBot.Models;
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BoosterBot
{
    internal class GameUtilities
    {
        private readonly BotConfig _config;
        private readonly ComponentMappings _mappings;
        private double _defaultConfidence = 0.95;

        // 1920x1080 reference constants for Confirm Your Deck modal & escalated recovery
        private const int RefCenterX = 960;
        private const int RefHeight = 1080;
        private const double ConfirmModalLeftRedMin = 0.22;
        private const double ConfirmModalLeftBlueMax = 0.05;
        private const double ConfirmModalRightBlueMin = 0.12;
        private const double ConfirmModalRightRedMax = 0.05;
        private const double ConfirmModalBodyDarkMin = 0.45;
        private const double CloseXRedRatioMin = 0.25;
        private const double CloseXWhiteRatioMin = 0.03;

        // 1920x1080 reference constants for centered full-screen announcement/event modals (e.g. XP Sprint "LET'S GO!")
        private const double AnnouncementCtaHalfMin = 0.35;
        private const double AnnouncementBtnWhiteMin = 0.03;
        private const double AnnouncementFlankDarkMin = 0.65;
        private const double AnnouncementFlankCtaMax = 0.15;
        private const double AnnouncementModalDarkMin = 0.55;
        private const double AnnouncementSideDarkMin = 0.65;

        // 1920x1080 reference constants for Conquest/Ladder Matchmaking screen
        // Calibrated against live 1920x1080 EN screenshot (snap-qdiag.png) + 42 negative SNAP screens:
        // Wide red CANCEL button: X=[863..1052], Y=[977..1048]; outer wings distinguish it from circular Close X (X=[926..994]).
        private const double MatchmakingWingRedMin = 0.40;
        private const double MatchmakingWingWhiteMax = 0.08;
        private const double MatchmakingCoreRedMin = 0.35;
        private const double MatchmakingCoreWhiteMin = 0.04;
        private const double MatchmakingFlankRedMax = 0.05;
        private const double MatchmakingDarkCyanMin = 0.65;
        private const double MatchmakingCyanGlowMin = 0.12;

        public GameUtilities(BotConfig config)
        {
            _config = config;
            _mappings = new ComponentMappings(config);
        }

        public void SetDefaultConfidence(double confidence) => _defaultConfidence = confidence;

        private (List<string> Logs, List<string> Results) ProcessChecks(List<(string Description, Func<IdentificationResult> IdentifyMethod)> checks)
        {
            var logs = new List<string>();
            var results = new List<string>();

            foreach (var (description, identifyMethod) in checks)
            {
                var id = identifyMethod();
                logs.AddRange(id.Logs);
                logs.Add("------------");
                results.Add($"{(id.IsMatch ? "X" : " ")} {description}");
            }

            return (logs, results);
        }

        public (List<string> Logs, List<string> Results) LogLadderGameState()
        {
            var logs = new List<string>();
            var results = new List<string>();
            _config.GetWindowPositions();

            var checks = new List<(string Description, Func<IdentificationResult> IdentifyMethod)>
            {
                ("MAIN_MENU", CanIdentifyMainMenu),
                ("MID_MATCH", CanIdentifyZeroEnergy),
                ("LADDER_MATCHMAKING", () => CanIdentifyLadderMatchmaking()),
                ("LADDER_MATCH (Retreat button)", () => CanIdentifyLadderRetreatBtn()),
                ("LADDER_MATCH (End turn button)", () => CanIdentifyEndTurnBtn()),
                ("LADDER_MATCH (Mid turn buttons)", () => CanIdentifyMidTurn()),
                ("LADDER_MATCH_END", () => CanIdentifyLadderMatchEnd()),
                ("EVENT_MENU", CanIdentifyEventMenu)
            };

            return ProcessChecks(checks);
        }

        public (List<string> Logs, List<string> Results) LogConquestGameState()
        {
            var logs = new List<string>();
            var results = new List<string>();
            _config.GetWindowPositions();

            var checks = new List<(string Description, Func<IdentificationResult> IdentifyMethod)>
            {
                ("MAIN_MENU", CanIdentifyMainMenu),
                ("RECONNECT_TO_GAME", CanIdentifyReconnectToGameBtn),
                ("MID_MATCH", CanIdentifyZeroEnergy),
                ("CONQUEST_NO_TICKETS", CanIdentifyConquestNoTickets),
                ("CONQUEST_ENTRANCE_FEE", () => CanIdentifyConquestEntranceFee()),
                ("CONQUEST_PREMATCH", CanIdentifyConquestPlayBtn),
                ("CONQUEST_LOBBY_PG", () => CanIdentifyConquestLobbyPG()),
                ("CONQUEST_LOBBY_SILVER", () => CanIdentifyConquestLobbySilver()),
                ("CONQUEST_LOBBY_GOLD", () => CanIdentifyConquestLobbyGold()),
                ("CONQUEST_LOBBY_INFINITE", () => CanIdentifyConquestLobbyInfinite()),
                ("CONQUEST_MATCHMAKING", () => CanIdentifyConquestMatchmaking()),
                ("CONQUEST_MATCH (Retreat button)", () => CanIdentifyConquestRetreatBtn()),
                ("CONQUEST_MATCH (End turn button)", () => CanIdentifyEndTurnBtn()),
                ("CONQUEST_MATCH (Mid turn buttons)", () => CanIdentifyMidTurn()),
                ("CONQUEST_ROUND_END", () => CanIdentifyConquestConcede()),
                ("CONQUEST_MATCH_END", () => CanIdentifyConquestMatchEnd()),
                ("CONQUEST_POSTMATCH_LOSS_SCREEN", CanIdentifyConquestLossContinue),
                ("CONQUEST_POSTMATCH_WIN_CONTINUE", CanIdentifyConquestWinNext),
                ("CONQUEST_POSTMATCH_WIN_TICKET", () => CanIdentifyConquestTicketClaim())
            };

            return ProcessChecks(checks);
        }

        public GameState DetermineLadderGameState(bool checkEvent = false)
        {
            _config.GetWindowPositions();

            if (CanIdentifyMainMenu().IsMatch) return GameState.MAIN_MENU;
            if (checkEvent && CanIdentifyEventMenu().IsMatch) return GameState.EVENT_MENU;
            if (CanIdentifyReconnectToGameBtn().IsMatch) return GameState.RECONNECT_TO_GAME;
            if (CanIdentifyLadderMatchmaking().IsMatch) return GameState.LADDER_MATCHMAKING;
            if (CanIdentifyLadderRetreatBtn().IsMatch) return GameState.LADDER_MATCH;
            if (checkEvent && CanIdentifyEventForfeitBtn().IsMatch) return GameState.LADDER_MATCH;
            if (CanIdentifyEndTurnBtn().IsMatch) return GameState.LADDER_MATCH;
            if (CanIdentifyMidTurn().IsMatch) return GameState.LADDER_MATCH;
            if (CanIdentifyLadderMatchEnd().IsMatch) return GameState.LADDER_MATCH_END;
            if (CanIdentifyZeroEnergy().IsMatch) return GameState.MID_MATCH;

            return GameState.UNKNOWN;
        }

        public GameState DetermineConquestGameState()
        {
            _config.GetWindowPositions();

            if (CanIdentifyMainMenu().IsMatch) return GameState.MAIN_MENU;
            if (CanIdentifyReconnectToGameBtn().IsMatch) return GameState.RECONNECT_TO_GAME;
            if (CanIdentifyConquestPlayBtn().IsMatch) return GameState.CONQUEST_PREMATCH;
            if (CanIdentifyConquestLobbyPG().IsMatch) return GameState.CONQUEST_LOBBY_PG;
            if (CanIdentifyConquestMatchmaking().IsMatch) return GameState.CONQUEST_MATCHMAKING;
            if (CanIdentifyConquestRetreatBtn().IsMatch) return GameState.CONQUEST_MATCH;
            if (CanIdentifyEndTurnBtn().IsMatch) return GameState.CONQUEST_MATCH;
            if (CanIdentifyMidTurn().IsMatch) return GameState.CONQUEST_MATCH;
            if (CanIdentifyConquestConcede().IsMatch) return GameState.CONQUEST_ROUND_END;
            if (CanIdentifyConquestMatchEnd().IsMatch) return GameState.CONQUEST_MATCH_END;
            if (CanIdentifyConquestLossContinue().IsMatch) return GameState.CONQUEST_POSTMATCH_LOSS_SCREEN;
            if (CanIdentifyConquestWinNext().IsMatch) return GameState.CONQUEST_POSTMATCH_WIN_CONTINUE;
            if (CanIdentifyConquestTicketClaim().IsMatch) return GameState.CONQUEST_POSTMATCH_WIN_TICKET;
            if (CanIdentifyZeroEnergy().IsMatch) return GameState.MID_MATCH;

            return GameState.UNKNOWN;
        }

        public GameState DetermineConquestLobbyTier()
        {
            _config.GetWindowPositions();

            if (CanIdentifyConquestLobbyPG().IsMatch) return GameState.CONQUEST_LOBBY_PG;
            if (CanIdentifyConquestLobbySilver().IsMatch) return GameState.CONQUEST_LOBBY_SILVER;
            if (CanIdentifyConquestLobbyGold().IsMatch) return GameState.CONQUEST_LOBBY_GOLD;
            if (CanIdentifyConquestLobbyInfinite().IsMatch) return GameState.CONQUEST_LOBBY_INFINITE;

            return GameState.UNKNOWN;
        }

        #region Check Helpers

        private IdentificationResult CheckSimilarity(Func<Rect> getAreaFunc, string referenceImagePath, double threshold = 0.95, bool cropOnly = false)
        {
            var area = getAreaFunc();
            // Respect lower caller-specified thresholds (e.g. 0.7 for matchmaking) while still capping at _defaultConfidence when downscaled.
            threshold = Math.Min(threshold, _defaultConfidence);
            return ImageUtilities.CheckImageAreaSimilarity(area, referenceImagePath, threshold, cropOnly: cropOnly);
        }

        private IdentificationResult CheckMultipleSimilarities(bool returnFirstFound = true, params(Func<Rect> GetAreaFunc, string ReferenceImagePath, double Threshold)[] checks)
        {
            var combinedLogs = new List<string>();
            foreach (var (getAreaFunc, referenceImagePath, threshold) in checks)
            {
                var result = CheckSimilarity(getAreaFunc, referenceImagePath, threshold);
                combinedLogs.AddRange(result.Logs);
                if (result.IsMatch && returnFirstFound)
                    return new IdentificationResult(true, combinedLogs);
            }
            return new IdentificationResult(false, combinedLogs);
        }

        private IdentificationResult CheckSequentially(bool returnFirstFound = true, params Func<bool, IdentificationResult>[] identificationMethods)
        {
            var combinedLogs = new List<string>();

            foreach (var method in identificationMethods)
            {
                var result = method(returnFirstFound);
                combinedLogs.AddRange(result.Logs);

                if (result.IsMatch && returnFirstFound)
                    return new IdentificationResult(true, combinedLogs);
            }

            // No match found; return false with combined logs
            return new IdentificationResult(false, combinedLogs);
        }

        #endregion

        #region Core UI

        public IdentificationResult CanIdentifyMainMenu()
            => CheckSimilarity(_mappings.GetBtnPlay, _mappings.REF_LADD_BTN_PLAY);

        public IdentificationResult CanIdentifyReconnectToGameBtn()
            => CheckSimilarity(_mappings.GetBtnPlay, _mappings.REF_BTN_RECONNECT_TO_GAME);

        public IdentificationResult CanIdentifyZeroEnergy()
            => CheckSimilarity(_mappings.GetEnergy, _mappings.REF_ICON_ZERO_ENERGY, 0.925);

        #endregion

        public IdentificationResult RunFullIdentifySequence(Func<bool, IdentificationResult> func, bool returnFirstFound = false)
            => func(returnFirstFound);

        #region Event

        public IdentificationResult CanIdentifyEventMenu()
            => CheckSimilarity(_mappings.GetBtnPlay, _mappings.REF_EVENT_BTN_PLAY, 0.85);

        public IdentificationResult CanIdentifyEventForfeitBtn(bool returnFirstFound = true)
            => CheckSimilarity(_mappings.GetLadderBtnRetreat, _mappings.REF_EVENT_BTN_FORFEIT);

        public IdentificationResult CanIdentifyActiveEventMatch(bool returnFirstFound = true)
            => CheckSequentially(returnFirstFound, CanIdentifyEventForfeitBtn, CanIdentifyEndTurnBtn, CanIdentifyMidTurn);

        #endregion

        #region Ladder

        public IdentificationResult CanIdentifyActiveLadderMatch(bool returnFirstFound = true)
            => CheckSequentially(returnFirstFound, CanIdentifyLadderRetreatBtn, CanIdentifyEndTurnBtn, CanIdentifyMidTurn);

        public IdentificationResult CanIdentifyLadderMatchmaking(bool returnFirstFound = true)
            => CheckMultipleSimilarities(returnFirstFound,
                    (_mappings.GetLadderMatchmakingCancel, _mappings.REF_LADD_BTN_MATCHMAKING_1, _defaultConfidence),
                    (_mappings.GetLadderMatchmakingCancel, _mappings.REF_LADD_BTN_MATCHMAKING_2, _defaultConfidence)
                );

        public IdentificationResult CanIdentifyLadderRetreatBtn(bool returnFirstFound = true)
            => CheckSimilarity(_mappings.GetLadderBtnRetreat, _mappings.REF_LADD_BTN_RETREAT);

        public IdentificationResult CanIdentifyLadderCollectRewardsBtn(bool returnFirstFound = true)
            => CheckSimilarity(_mappings.GetConquestBtnCollect, _mappings.REF_LADD_BTN_COLLECT_REWARDS);

        public IdentificationResult CanIdentifyLadderMatchEndNextBtn(bool returnFirstFound = true)
            => CheckSimilarity(_mappings.GetConquestBtnMatchEndNext2, _mappings.REF_LADD_BTN_MATCH_END_NEXT);

        public IdentificationResult CanIdentifyLadderMatchEnd(bool returnFirstFound = true)
            => CheckSequentially(returnFirstFound, CanIdentifyLadderCollectRewardsBtn, CanIdentifyLadderMatchEndNextBtn);

        #endregion

        #region Conquest

        public IdentificationResult CanIdentifyActiveConquestMatch()
            => CheckSequentially(returnFirstFound: true, CanIdentifyConquestRetreatBtn, CanIdentifyEndTurnBtn, CanIdentifyMidTurn);

        public IdentificationResult CanIdentifyConquestPlayBtn()
            => CheckSimilarity(_mappings.GetBtnPlay, _mappings.REF_CONQ_BTN_PLAY);

        public IdentificationResult CanIdentifyAnyConquestLobby()
            => CheckSequentially(returnFirstFound: true, CanIdentifyConquestLobbyPG, CanIdentifyConquestLobbySilver, CanIdentifyConquestLobbyGold, CanIdentifyConquestLobbyInfinite);

        public IdentificationResult CanIdentifyConquestEntranceFee(bool returnFirstFound = true)
            => CheckSimilarity(_mappings.GetConquestVictoryNext, _mappings.REF_CONQ_LBL_ENTRANCE_FEE);

        public IdentificationResult CanIdentifyConquestNoTickets()
            => CheckSimilarity(_mappings.GetConquestOwnedTicketsIcon, _mappings.REF_CONQ_LBL_NO_TICKETS);

        public IdentificationResult CanIdentifyConquestLobbyPG(bool returnFirstFound = true)
            => CheckMultipleSimilarities(returnFirstFound,
                    (_mappings.GetConquestLobbyRewardCrop, _mappings.REF_CONQ_LBL_LOBBY_PG_3, _defaultConfidence),
                    (_mappings.GetConquestLobbySelection, _mappings.REF_CONQ_LBL_LOBBY_PG_1, _defaultConfidence),
                    (_mappings.GetConquestBannerCrop, _mappings.REF_CONQ_LBL_LOBBY_PG_2, _defaultConfidence)
                );

        public IdentificationResult CanIdentifyConquestLobbySilver(bool returnFirstFound = true)
            => CheckMultipleSimilarities(returnFirstFound,
                    (_mappings.GetConquestLobbyRewardCrop, _mappings.REF_CONQ_LBL_LOBBY_SILVER_4, _defaultConfidence),
                    (_mappings.GetConquestLobbySelection, _mappings.REF_CONQ_LBL_LOBBY_SILVER_1, _defaultConfidence),
                    (_mappings.GetConquestLobbySelection, _mappings.REF_CONQ_LBL_LOBBY_SILVER_2, _defaultConfidence),
                    (_mappings.GetConquestBannerCrop, _mappings.REF_CONQ_LBL_LOBBY_SILVER_3, _defaultConfidence)
                );

        public IdentificationResult CanIdentifyConquestLobbyGold(bool returnFirstFound = true)
            => CheckMultipleSimilarities(returnFirstFound,
                    (_mappings.GetConquestLobbyRewardCrop, _mappings.REF_CONQ_LBL_LOBBY_GOLD_4, _defaultConfidence),
                    (_mappings.GetConquestLobbySelection, _mappings.REF_CONQ_LBL_LOBBY_GOLD_1, _defaultConfidence),
                    (_mappings.GetConquestLobbySelection, _mappings.REF_CONQ_LBL_LOBBY_GOLD_2, _defaultConfidence),
                    (_mappings.GetConquestBannerCrop, _mappings.REF_CONQ_LBL_LOBBY_GOLD_3, _defaultConfidence)
                );

        public IdentificationResult CanIdentifyConquestLobbyInfinite(bool returnFirstFound = true)
            => CheckMultipleSimilarities(returnFirstFound,
                    (_mappings.GetConquestLobbyRewardCrop, _mappings.REF_CONQ_LBL_LOBBY_INFINITE_4, _defaultConfidence),
                    (_mappings.GetConquestLobbySelection, _mappings.REF_CONQ_LBL_LOBBY_INFINITE_1, _defaultConfidence),
                    (_mappings.GetConquestLobbySelection, _mappings.REF_CONQ_LBL_LOBBY_INFINITE_2, _defaultConfidence),
                    (_mappings.GetConquestBannerCrop, _mappings.REF_CONQ_LBL_LOBBY_INFINITE_3, _defaultConfidence)
                );

        public IdentificationResult CanIdentifyConquestMatchmaking(bool returnFirstFound = true)
        {
            if (CanIdentifyMatchmakingScreen(out var details))
                return new IdentificationResult(true, [$"   MATCHMAKING_LOCKBITS: True ({details})"]);

            return CheckMultipleSimilarities(returnFirstFound,
                    (_mappings.GetConquestMatchmakingCancel, _mappings.REF_CONQ_BTN_MATCHMAKING_1, 0.7),
                    (_mappings.GetConquestMatchmakingCancel, _mappings.REF_CONQ_BTN_MATCHMAKING_2, 0.7)
                );
        }

        public IdentificationResult CanIdentifyConquestRetreatBtn(bool returnFirstFound = true)
            => CheckMultipleSimilarities(returnFirstFound,
                    (_mappings.GetConquestBtnRetreat, _mappings.REF_CONQ_BTN_RETREAT_1, _defaultConfidence),
                    (_mappings.GetConquestBtnRetreat, _mappings.REF_CONQ_BTN_RETREAT_2, _defaultConfidence)
                );

        public IdentificationResult CanIdentifyEndTurnBtn(bool returnFirstFound = true)
            => CheckSimilarity(_mappings.GetConquestBtnEndTurn, _mappings.REF_CONQ_BTN_END_TURN);

        public IdentificationResult CanIdentifyMidTurn(bool returnFirstFound = true)
            => CheckMultipleSimilarities(returnFirstFound,
                    (_mappings.GetConquestBtnWaiting, _mappings.REF_CONQ_BTN_WAITING_1, _defaultConfidence),
                    (_mappings.GetConquestBtnWaiting, _mappings.REF_CONQ_BTN_WAITING_2, _defaultConfidence),
                    (_mappings.GetConquestBtnWaiting, _mappings.REF_CONQ_BTN_PLAYING, _defaultConfidence),
                    (_mappings.GetConquestBtnWaiting, _mappings.REF_CONQ_BTN_PLAYING_2, _defaultConfidence)
                );

        public IdentificationResult CanIdentifyConquestConcede(bool returnFirstFound = true)
            => CheckMultipleSimilarities(returnFirstFound,
                    (_mappings.GetConquestBtnConcede, _mappings.REF_CONQ_BTN_CONCEDE_1, _defaultConfidence),
                    (_mappings.GetConquestBtnConcede, _mappings.REF_CONQ_BTN_CONCEDE_2, _defaultConfidence)
                );

        public IdentificationResult CanIdentifyConquestMatchEnd(bool returnFirstFound = true)
            => CheckSequentially(returnFirstFound, CanIdentifyConquestMatchEndNext1, CanIdentifyConquestMatchEndNext2);

        public IdentificationResult CanIdentifyConquestMatchEndNext1(bool returnFirstFound = true)
            => CheckSimilarity(_mappings.GetConquestBtnMatchEndNext1, _mappings.REF_CONQ_BTN_MATCH_END_1);

        public IdentificationResult CanIdentifyConquestMatchEndNext2(bool returnFirstFound = true)
            => CheckSimilarity(_mappings.GetConquestBtnMatchEndNext2, _mappings.REF_CONQ_BTN_MATCH_END_2);

        public IdentificationResult CanIdentifyConquestLossContinue()
            => CheckSimilarity(_mappings.GetConquestBtnContinue, _mappings.REF_CONQ_BTN_CONTINUE);

        public IdentificationResult CanIdentifyConquestWinNext()
            => CheckSimilarity(_mappings.GetConquestVictoryNext, _mappings.REF_CONQ_BTN_WIN_NEXT);

        public IdentificationResult CanIdentifyConquestTicketClaim(bool returnFirstFound = true)
            => CheckMultipleSimilarities(returnFirstFound,
                    (_mappings.GetConquestTicketClaim, _mappings.REF_CONQ_BTN_WIN_TICKET, 0.8),
                    (_mappings.GetConquestTicketClaim, _mappings.REF_CONQ_BTN_WIN_TICKET_2, 0.8),
                    (_mappings.GetConquestTicketClaim, _mappings.REF_CONQ_BTN_WIN_TICKET_3, 0.8)
                );

        #endregion

        public void ResetClick() => SystemUtilities.Click(_config.ResetPoint);

        // Click the real MAIN nav tab center (960, 1015 on 1080p) instead of Window.Bottom - 5 (Y=1075),
        // which hits the Windows taskbar/bottom screen edge and disrupts Main Menu detection.
        public void ResetMenu() => ClickMainMenuNav();

        public void ClearError() => SystemUtilities.Click(_config.ClearErrorPoint);

        /// <summary>
        /// Simulates attempting to play four cards in your hand to random locations.
        /// </summary>
        public void PlayHand()
        {
            var rand = new Random();

            // Randomize the order in which cards are attempted to be played:
            int[] handPos = { 0, 1, 2, 3 };
            for (int i = handPos.Length - 1; i > 0; i--)
            {
                int j = rand.Next(0, i + 1);
                (handPos[j], handPos[i]) = (handPos[i], handPos[j]);
            }

            // Attempt to play cards from hand to random locations. Will exit early if zero energy is detected.
            MouseUtilities.MoveCard(_config.Cards[handPos[0]], _config.Locations[rand.Next(3)], _config.ResetPoint);
            _config.GetWindowPositions(); if (CanIdentifyZeroEnergy().IsMatch) goto Exit;
            MouseUtilities.MoveCard(_config.Cards[handPos[1]], _config.Locations[rand.Next(3)], _config.ResetPoint);
            _config.GetWindowPositions(); if (CanIdentifyZeroEnergy().IsMatch) goto Exit;
            MouseUtilities.MoveCard(_config.Cards[handPos[2]], _config.Locations[rand.Next(3)], _config.ResetPoint);
            _config.GetWindowPositions(); if (CanIdentifyZeroEnergy().IsMatch) goto Exit;
            MouseUtilities.MoveCard(_config.Cards[handPos[3]], _config.Locations[rand.Next(3)], _config.ResetPoint);

            Exit:
                ResetClick();
        }

        /// <summary>
        /// SNAP
        /// </summary>
        /// <returns></returns>
        public bool ClickSnap()
        {
            SystemUtilities.Click(_config.SnapPoint);
            Logger.Log(_config.Localizer, "Log_OhSnap", _config.LogPath);

            return true;
        }

        /// <summary>
        /// Simulates clicking the "Play" button while on the main menu.
        /// </summary>
        public void ClickPlay() => SystemUtilities.Click(_config.PlayPoint);

        /// <summary>
        /// Simulates clicking the "Cancel" button during matchmaking.
        /// </summary>
        public void ClickCancel() => SystemUtilities.Click(_config.CancelPoint);

        /// <summary>
        /// Simulates clicking the "Next"/"Collect Rewards" button while in a match.
        /// </summary>
        public void ClickNext() => SystemUtilities.Click(_config.NextPoint);

        /// <summary>
        /// Simulates clicking the "Claim" button after winning a Conquest match.
        /// </summary>
        public void ClickClaim() => SystemUtilities.Click(_config.ClaimPoint);

        /// <summary>
        /// Simulates clicks to from a match.
        /// </summary>
        public void ClickRetreat()
        {
            _config.GetWindowPositions();
            SystemUtilities.Click(_config.RetreatPoint);

            Thread.Sleep(1000);
            SystemUtilities.Click(_config.RetreatConfirmPoint);

            Thread.Sleep(5000);
        }

		/// <summary>
		/// Simulates clicks to from a match.
		/// </summary>
		public void ClickConcede()
		{
			_config.GetWindowPositions();
			SystemUtilities.Click(_config.ConcedePoint);

			Thread.Sleep(1000);
			SystemUtilities.Click(_config.ConcedeConfirmPoint);

			Thread.Sleep(5000);
		}

		public void PressEscKey() => SendKeys.SendWait("{ESC}");

        public void ClickConfirmDeckNotReady() => SystemUtilities.Click(_config.ConquestDeckNotReadyPoint);

        public void ClickConfirmDeckConfirm() => SystemUtilities.Click(_config.ConquestDeckConfirmPoint);

        public void ClickLeftBlackEdgeDismiss()
        {
            _config.Window = SystemUtilities.GetGameWindowLocation();
            int winW = _config.Window.Right - _config.Window.Left;
            int winH = _config.Window.Bottom - _config.Window.Top;
            if (winW <= 0 || winH <= 0)
                return;

            double winScaleY = winH / (double)RefHeight;
            int sx = _config.Window.Left + (int)Math.Round(winW / 2.0 + (200 - RefCenterX) * winScaleY);
            int sy = _config.Window.Top + (int)Math.Round(540 * winScaleY);
            sx = Math.Clamp(sx, _config.Window.Left + 10, _config.Window.Right - 10);
            sy = Math.Clamp(sy, _config.Window.Top + 10, _config.Window.Bottom - 10);

            SystemUtilities.Click(sx, sy);
        }

        public void ClickMainMenuNav()
        {
            _config.Window = SystemUtilities.GetGameWindowLocation();
            int winW = _config.Window.Right - _config.Window.Left;
            int winH = _config.Window.Bottom - _config.Window.Top;
            if (winW <= 0 || winH <= 0)
                return;

            double winScaleY = winH / (double)RefHeight;
            int sx = _config.Window.Left + (int)Math.Round(winW / 2.0);
            int sy = _config.Window.Top + (int)Math.Round(1015 * winScaleY);
            sx = Math.Clamp(sx, _config.Window.Left + 10, _config.Window.Right - 10);
            sy = Math.Clamp(sy, _config.Window.Top + 10, _config.Window.Bottom - 10);

            SystemUtilities.Click(sx, sy);
        }

        public bool CanIdentifyConfirmDeckModal() => CanIdentifyConfirmDeckModal(out _);

        public bool CanIdentifyConfirmDeckModal(out string details)
        {
            details = string.Empty;
            if (!File.Exists(BotConfig.DefaultImageLocation))
                return false;

            try
            {
                using var bmp = new Bitmap(BotConfig.DefaultImageLocation);
                var (leftRed, leftBlue, _) = MeasureRefBoxRatios(bmp, 780, 715, 940, 760);
                var (rightRed, rightBlue, _) = MeasureRefBoxRatios(bmp, 980, 715, 1140, 760);
                var (_, _, bodyDark) = MeasureRefBoxRatios(bmp, 760, 620, 1160, 690);

                details = $"leftRed={leftRed:F3}, leftBlue={leftBlue:F3}, rightBlue={rightBlue:F3}, rightRed={rightRed:F3}, bodyDark={bodyDark:F3}";

                return leftRed >= ConfirmModalLeftRedMin
                    && leftBlue <= ConfirmModalLeftBlueMax
                    && rightBlue >= ConfirmModalRightBlueMin
                    && rightRed <= ConfirmModalRightRedMax
                    && bodyDark >= ConfirmModalBodyDarkMin;
            }
            catch (Exception ex)
            {
                details = $"error={ex.Message}";
                return false;
            }
        }

        public bool TryDismissConfirmDeckModal()
        {
            if (!CanIdentifyConfirmDeckModal(out var details))
                return false;

            Logger.Log(_config.Localizer,
                $"[AntiStuck] Detected Confirm Your Deck modal ({details}); clicking Not Ready at ({_config.ConquestDeckNotReadyPoint.X},{_config.ConquestDeckNotReadyPoint.Y}).",
                _config.LogPath,
                directWrite: true);
            ClickConfirmDeckNotReady();
            Thread.Sleep(1200);
            return true;
        }

        public bool CanIdentifyMatchmakingScreen() => CanIdentifyMatchmakingScreen(out _);

        public bool CanIdentifyMatchmakingScreen(out string details)
        {
            details = string.Empty;
            if (!File.Exists(BotConfig.DefaultImageLocation))
                return false;

            try
            {
                using var bmp = new Bitmap(BotConfig.DefaultImageLocation);
                var leftWing = MeasureMatchmakingBox(bmp, 868, 995, 912, 1030);
                var rightWing = MeasureMatchmakingBox(bmp, 1008, 995, 1048, 1030);
                var btnCore = MeasureMatchmakingBox(bmp, 918, 996, 1002, 1026);
                var flankLeft = MeasureMatchmakingBox(bmp, 760, 982, 855, 1044);
                var flankRight = MeasureMatchmakingBox(bmp, 1065, 982, 1160, 1044);
                var arenaLeft = MeasureMatchmakingBox(bmp, 600, 500, 820, 880);
                var arenaRight = MeasureMatchmakingBox(bmp, 1100, 500, 1320, 880);
                var vsCenter = MeasureMatchmakingBox(bmp, 880, 440, 1040, 600);
                var waitTimeStrip = MeasureMatchmakingBox(bmp, 800, 900, 1120, 945);

                details = $"lwR={leftWing.RedRatio:F3}, rwR={rightWing.RedRatio:F3}, coreR={btnCore.RedRatio:F3}, coreW={btnCore.WhiteRatio:F3}, flDC={flankLeft.DarkOrCyanRatio:F3}, frDC={flankRight.DarkOrCyanRatio:F3}, alDC={arenaLeft.DarkOrCyanRatio:F3}, arDC={arenaRight.DarkOrCyanRatio:F3}, vsC={vsCenter.CyanRatio:F3}, wtC={waitTimeStrip.CyanRatio:F3}";

                return leftWing.RedRatio >= MatchmakingWingRedMin
                    && leftWing.WhiteRatio <= MatchmakingWingWhiteMax
                    && rightWing.RedRatio >= MatchmakingWingRedMin
                    && rightWing.WhiteRatio <= MatchmakingWingWhiteMax
                    && btnCore.RedRatio >= MatchmakingCoreRedMin
                    && btnCore.WhiteRatio >= MatchmakingCoreWhiteMin
                    && flankLeft.RedRatio <= MatchmakingFlankRedMax
                    && flankLeft.DarkOrCyanRatio >= MatchmakingDarkCyanMin
                    && flankRight.RedRatio <= MatchmakingFlankRedMax
                    && flankRight.DarkOrCyanRatio >= MatchmakingDarkCyanMin
                    && arenaLeft.RedRatio <= MatchmakingFlankRedMax
                    && arenaLeft.DarkOrCyanRatio >= MatchmakingDarkCyanMin
                    && arenaRight.RedRatio <= MatchmakingFlankRedMax
                    && arenaRight.DarkOrCyanRatio >= MatchmakingDarkCyanMin
                    && (vsCenter.CyanRatio >= MatchmakingCyanGlowMin || waitTimeStrip.CyanRatio >= MatchmakingCyanGlowMin);
            }
            catch (Exception ex)
            {
                details = $"error={ex.Message}";
                return false;
            }
        }

        private static (double RedRatio, double WhiteRatio, double CyanRatio, double DarkOrCyanRatio) MeasureMatchmakingBox(
            Bitmap bmp, int left1080, int top1080, int right1080, int bottom1080)
        {
            var rect = MapRefBox(bmp.Width, bmp.Height, left1080, top1080, right1080, bottom1080);
            if (rect.Width <= 0 || rect.Height <= 0)
                return (0, 0, 0, 0);

            var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int byteCount = Math.Abs(data.Stride) * rect.Height;
                byte[] buf = new byte[byteCount];
                Marshal.Copy(data.Scan0, buf, 0, byteCount);

                int total = rect.Width * rect.Height;
                int red = 0;
                int white = 0;
                int cyan = 0;
                int darkOrCyan = 0;

                for (int y = 0; y < rect.Height; y++)
                {
                    int rowOffset = y * data.Stride;
                    for (int x = 0; x < rect.Width; x++)
                    {
                        int idx = rowOffset + (x * 4);
                        byte b = buf[idx];
                        byte g = buf[idx + 1];
                        byte r = buf[idx + 2];

                        if (r >= 85 && (r - g) >= 35 && (r - b) >= 35)
                            red++;

                        if (r >= 190 && g >= 190 && b >= 190)
                            white++;

                        bool isCyan = b >= 80 && g >= 60 && (b - r) >= 25 && (g - r) >= 15;
                        if (isCyan)
                            cyan++;

                        if ((r <= 50 && g <= 95 && b <= 115 && b >= r) || isCyan)
                            darkOrCyan++;
                    }
                }

                return (red / (double)total, white / (double)total, cyan / (double)total, darkOrCyan / (double)total);
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        public bool TryClickModalCloseX()
        {
            if (!File.Exists(BotConfig.DefaultImageLocation))
                return false;

            // Never click the matchmaking CANCEL button, which sits in the same bottom-center Y band as Modal Close X
            if (CanIdentifyMatchmakingScreen(out _))
                return false;

            try
            {
                int closeY1080;
                double redRatio;
                double whiteRatio;
                bool detected;

                using (var bmp = new Bitmap(BotConfig.DefaultImageLocation))
                {
                    detected = DetectModalCloseX(bmp, out closeY1080, out redRatio, out whiteRatio);
                }

                if (!detected)
                    return false;

                _config.Window = SystemUtilities.GetGameWindowLocation();
                int winW = _config.Window.Right - _config.Window.Left;
                int winH = _config.Window.Bottom - _config.Window.Top;
                if (winW <= 0 || winH <= 0)
                    return false;

                double winScaleY = winH / (double)RefHeight;
                int sx = _config.Window.Left + (int)Math.Round(winW / 2.0);
                int sy = _config.Window.Top + (int)Math.Round(closeY1080 * winScaleY);
                sx = Math.Clamp(sx, _config.Window.Left + 10, _config.Window.Right - 10);
                sy = Math.Clamp(sy, _config.Window.Top + 10, _config.Window.Bottom - 10);

                Logger.Log(_config.Localizer,
                    $"[AntiStuck] Detected modal close X (red={redRatio:F3}, white={whiteRatio:F3}); clicking ({sx},{sy}).",
                    _config.LogPath,
                    directWrite: true);
                SystemUtilities.Click(sx, sy);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public bool CanIdentifyCenteredAnnouncementModal()
            => CanIdentifyCenteredAnnouncementModal(out _, out _, out _);

        public bool CanIdentifyCenteredAnnouncementModal(out int buttonCenterX1080, out int buttonCenterY1080, out string details)
        {
            buttonCenterX1080 = RefCenterX;
            buttonCenterY1080 = 778;
            details = string.Empty;

            if (!File.Exists(BotConfig.DefaultImageLocation))
                return false;

            try
            {
                using var bmp = new Bitmap(BotConfig.DefaultImageLocation);
                if (DetectModalCloseX(bmp, out _, out double closeXRed, out double closeXWhite))
                {
                    details = $"hasCloseX(red={closeXRed:F3}, white={closeXWhite:F3})";
                    return false;
                }

                var leftHalf = MeasureAnnouncementBox(bmp, 865, 750, 960, 806);
                var rightHalf = MeasureAnnouncementBox(bmp, 960, 750, 1055, 806);
                var btnCore = MeasureAnnouncementBox(bmp, 875, 758, 1045, 798);
                var flankLeft = MeasureAnnouncementBox(bmp, 745, 750, 850, 806);
                var flankRight = MeasureAnnouncementBox(bmp, 1070, 750, 1175, 806);
                var modalBox = MeasureAnnouncementBox(bmp, 760, 350, 1160, 720);
                var sideLeft = MeasureAnnouncementBox(bmp, 600, 360, 740, 720);
                var sideRight = MeasureAnnouncementBox(bmp, 1180, 360, 1320, 720);

                int totalCtaCount = leftHalf.CtaCount + rightHalf.CtaCount;
                if (totalCtaCount > 0 && bmp.Height > 0)
                {
                    double scaleY = bmp.Height / (double)RefHeight;
                    double avgX = (leftHalf.SumX + rightHalf.SumX) / (double)totalCtaCount;
                    double avgY = (leftHalf.SumY + rightHalf.SumY) / (double)totalCtaCount;
                    buttonCenterX1080 = Math.Clamp((int)Math.Round(RefCenterX + (avgX - bmp.Width / 2.0) / scaleY), 940, 980);
                    buttonCenterY1080 = Math.Clamp((int)Math.Round(avgY / scaleY), 760, 796);
                }

                details = $"ctaL={leftHalf.CtaRatio:F3}, ctaR={rightHalf.CtaRatio:F3}, btnW={btnCore.WhiteRatio:F3}, flkLD={flankLeft.DarkRatio:F3}, flkRD={flankRight.DarkRatio:F3}, flkLC={flankLeft.CtaRatio:F3}, flkRC={flankRight.CtaRatio:F3}, modD={modalBox.DarkRatio:F3}, sidLD={sideLeft.DarkRatio:F3}, sidRD={sideRight.DarkRatio:F3}";

                return leftHalf.CtaRatio >= AnnouncementCtaHalfMin
                    && rightHalf.CtaRatio >= AnnouncementCtaHalfMin
                    && btnCore.WhiteRatio >= AnnouncementBtnWhiteMin
                    && flankLeft.DarkRatio >= AnnouncementFlankDarkMin
                    && flankRight.DarkRatio >= AnnouncementFlankDarkMin
                    && flankLeft.CtaRatio <= AnnouncementFlankCtaMax
                    && flankRight.CtaRatio <= AnnouncementFlankCtaMax
                    && modalBox.DarkRatio >= AnnouncementModalDarkMin
                    && sideLeft.DarkRatio >= AnnouncementSideDarkMin
                    && sideRight.DarkRatio >= AnnouncementSideDarkMin;
            }
            catch (Exception ex)
            {
                details = $"error={ex.Message}";
                return false;
            }
        }

        public bool TryClickCenteredAnnouncementButton()
        {
            if (!CanIdentifyCenteredAnnouncementModal(out int btnX1080, out int btnY1080, out string details))
                return false;

            _config.Window = SystemUtilities.GetGameWindowLocation();
            int winW = _config.Window.Right - _config.Window.Left;
            int winH = _config.Window.Bottom - _config.Window.Top;
            if (winW <= 0 || winH <= 0)
                return false;

            double winScaleY = winH / (double)RefHeight;
            int sx = _config.Window.Left + (int)Math.Round(winW / 2.0 + (btnX1080 - RefCenterX) * winScaleY);
            int sy = _config.Window.Top + (int)Math.Round(btnY1080 * winScaleY);
            sx = Math.Clamp(sx, _config.Window.Left + 10, _config.Window.Right - 10);
            sy = Math.Clamp(sy, _config.Window.Top + 10, _config.Window.Bottom - 10);

            Logger.Log(_config.Localizer,
                $"[AntiStuck] Detected centered announcement popup ({details}); clicking centered button at ({sx},{sy}) and returning to Main Menu.",
                _config.LogPath,
                directWrite: true);
            SystemUtilities.Click(sx, sy);
            return true;
        }

        private static bool DetectModalCloseX(Bitmap bmp, out int closeY1080, out double redRatio, out double whiteRatio)
        {
            closeY1080 = 1021;
            redRatio = 0;
            whiteRatio = 0;

            var rect = MapRefBox(bmp.Width, bmp.Height, 926, 976, 994, 1054);
            if (rect.Width <= 0 || rect.Height <= 0)
                return false;

            var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int byteCount = Math.Abs(data.Stride) * rect.Height;
                byte[] buf = new byte[byteCount];
                Marshal.Copy(data.Scan0, buf, 0, byteCount);

                int total = rect.Width * rect.Height;
                int redCount = 0;
                int whiteCount = 0;
                int minY = int.MaxValue;
                int maxY = -1;

                for (int y = 0; y < rect.Height; y++)
                {
                    int rowOffset = y * data.Stride;
                    for (int x = 0; x < rect.Width; x++)
                    {
                        int idx = rowOffset + (x * 4);
                        byte b = buf[idx];
                        byte g = buf[idx + 1];
                        byte r = buf[idx + 2];

                        if (r >= 150 && g <= 95 && b <= 95 && (r - Math.Max(g, b)) >= 60)
                        {
                            redCount++;
                            int absY = rect.Top + y;
                            if (absY < minY) minY = absY;
                            if (absY > maxY) maxY = absY;
                        }

                        if (r >= 220 && g >= 220 && b >= 220)
                            whiteCount++;
                    }
                }

                redRatio = total > 0 ? redCount / (double)total : 0;
                whiteRatio = total > 0 ? whiteCount / (double)total : 0;
                if (redRatio >= CloseXRedRatioMin && whiteRatio >= CloseXWhiteRatioMin)
                {
                    if (maxY >= minY && bmp.Height > 0)
                    {
                        double scaleY = bmp.Height / (double)RefHeight;
                        closeY1080 = Math.Clamp((int)Math.Round(((minY + maxY) / 2.0) / scaleY), 995, 1035);
                    }
                    return true;
                }

                return false;
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        private static bool IsAnnouncementCtaColor(byte r, byte g, byte b)
        {
            bool isPurple = b >= 75 && r >= 35 && (b - g) >= 35;
            bool isBlueCyan = b >= 110 && (b - r) >= 45 && g <= 230;
            return isPurple || isBlueCyan;
        }

        private static bool IsDimmedDarkPixel(byte r, byte g, byte b)
            => r < 60 && g < 60 && b < 75;

        private static (double CtaRatio, double WhiteRatio, double DarkRatio, int CtaCount, long SumX, long SumY) MeasureAnnouncementBox(
            Bitmap bmp, int left1080, int top1080, int right1080, int bottom1080)
        {
            var rect = MapRefBox(bmp.Width, bmp.Height, left1080, top1080, right1080, bottom1080);
            if (rect.Width <= 0 || rect.Height <= 0)
                return (0, 0, 0, 0, 0, 0);

            var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int byteCount = Math.Abs(data.Stride) * rect.Height;
                byte[] buf = new byte[byteCount];
                Marshal.Copy(data.Scan0, buf, 0, byteCount);

                int total = rect.Width * rect.Height;
                int cta = 0;
                int white = 0;
                int dark = 0;
                long sumX = 0;
                long sumY = 0;

                for (int y = 0; y < rect.Height; y++)
                {
                    int rowOffset = y * data.Stride;
                    int absY = rect.Top + y;
                    for (int x = 0; x < rect.Width; x++)
                    {
                        int idx = rowOffset + (x * 4);
                        byte b = buf[idx];
                        byte g = buf[idx + 1];
                        byte r = buf[idx + 2];

                        if (IsAnnouncementCtaColor(r, g, b))
                        {
                            cta++;
                            sumX += rect.Left + x;
                            sumY += absY;
                        }

                        if (r >= 190 && g >= 190 && b >= 190)
                            white++;

                        if (IsDimmedDarkPixel(r, g, b))
                            dark++;
                    }
                }

                return (cta / (double)total, white / (double)total, dark / (double)total, cta, sumX, sumY);
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        private static Rectangle MapRefBox(int bmpWidth, int bmpHeight, int left1080, int top1080, int right1080, int bottom1080)
        {
            double scaleY = bmpHeight / (double)RefHeight;
            double centerX = bmpWidth / 2.0;

            int x1 = Math.Clamp((int)Math.Round(centerX + (left1080 - RefCenterX) * scaleY), 0, Math.Max(0, bmpWidth - 1));
            int x2 = Math.Clamp((int)Math.Round(centerX + (right1080 - RefCenterX) * scaleY), x1, bmpWidth);
            int y1 = Math.Clamp((int)Math.Round(top1080 * scaleY), 0, Math.Max(0, bmpHeight - 1));
            int y2 = Math.Clamp((int)Math.Round(bottom1080 * scaleY), y1, bmpHeight);

            return new Rectangle(x1, y1, Math.Max(0, x2 - x1), Math.Max(0, y2 - y1));
        }

        private static (double RedRatio, double BlueRatio, double DarkRatio) MeasureRefBoxRatios(Bitmap bmp, int left1080, int top1080, int right1080, int bottom1080)
        {
            var rect = MapRefBox(bmp.Width, bmp.Height, left1080, top1080, right1080, bottom1080);
            if (rect.Width <= 0 || rect.Height <= 0)
                return (0, 0, 0);

            var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int byteCount = Math.Abs(data.Stride) * rect.Height;
                byte[] buf = new byte[byteCount];
                Marshal.Copy(data.Scan0, buf, 0, byteCount);

                int total = rect.Width * rect.Height;
                int red = 0;
                int blue = 0;
                int dark = 0;

                for (int y = 0; y < rect.Height; y++)
                {
                    int rowOffset = y * data.Stride;
                    for (int x = 0; x < rect.Width; x++)
                    {
                        int idx = rowOffset + (x * 4);
                        byte b = buf[idx];
                        byte g = buf[idx + 1];
                        byte r = buf[idx + 2];

                        if (r >= 90 && (r - g) >= 35 && (r - b) >= 35)
                            red++;
                        if (b >= 100 && (b - r) >= 45)
                            blue++;
                        if (r < 55 && g < 55 && b < 65)
                            dark++;
                    }
                }

                return (red / (double)total, blue / (double)total, dark / (double)total);
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        public void BlindReset()
        {
            _config.GetWindowPositions();
            var rand = new Random();
            Logger.Log(_config.Localizer, "Log_BlindReset", _config.LogPath);

            // If already on Main Menu, do not blind-click away from it
            if (CanIdentifyMainMenu().IsMatch)
                return;

            // Never blind-click (ClearError hits 960,1030 = CANCEL, and ESC cancels queue) while matchmaking is active
            if (CanIdentifyMatchmakingScreen(out var mmDetails))
            {
                Logger.Log(_config.Localizer,
                    $"[AntiStuck] Matchmaking screen detected during BlindReset ({mmDetails}); skipping blind clicks to avoid self-cancel.",
                    _config.LogPath,
                    directWrite: true);
                return;
            }

            // If a Confirm Your Deck modal is open, safely dismiss it via Not Ready and return immediately
            if (TryDismissConfirmDeckModal())
            {
                Thread.Sleep(rand.Next(500, 750));
                return;
            }

            // If a modal with bottom-center red Close X (e.g. "Aw, Snap!" news error) is open, close it cleanly
            if (TryClickModalCloseX())
            {
                Thread.Sleep(rand.Next(800, 1200));
                return;
            }

            ResetClick();
            Thread.Sleep(rand.Next(500, 750));
            ClearError();
            Thread.Sleep(rand.Next(500, 750));
            ClickNext();
            Thread.Sleep(rand.Next(500, 750));
            ClearError();
            Thread.Sleep(rand.Next(500, 750));
            ResetClick();
            Thread.Sleep(rand.Next(500, 750));
            ClickClaim();
            Thread.Sleep(rand.Next(500, 750));
            PressEscKey();
            Thread.Sleep(rand.Next(500, 750));
            PressEscKey();
            Thread.Sleep(rand.Next(500, 750));
            ResetClick();
            Thread.Sleep(rand.Next(500, 750));
            ClearError();
            Thread.Sleep(rand.Next(500, 750));
            ClearError();
            Thread.Sleep(rand.Next(500, 750));
        }

        public LeadStatus GetLeadStatus()
        {
            bool[] lanes = new bool[3];

            // Check color points of three lanes. If orange, lane is leading.
            lanes[0] = IsWinning(_config.LaneColorPoint1);
            lanes[1] = IsWinning(_config.LaneColorPoint2);
            lanes[2] = IsWinning(_config.LaneColorPoint3);

            int winning = 0;
            foreach (var lane in lanes)
                if (lane)
                    winning++;

            // Return array of lane results
            var status = winning switch
            {
                3 => LeadStatus.WINNING_THREE,
                2 => LeadStatus.WINNING_TWO,
                1 => LeadStatus.LOSING_TWO,
                0 => LeadStatus.LOSING_THREE,
                _ => LeadStatus.LOSING_THREE
            };

            return status;
        }

        public static bool IsWinning(Point point, string imagePath = BotConfig.DefaultImageLocation)
        {
            using (Bitmap image = new Bitmap(imagePath))
            {
                // Ensure the point is within the bounds of the image
                if (point.X < 0 || point.Y < 0 || point.X >= image.Width || point.Y >= image.Height)
                    throw new ArgumentOutOfRangeException("Point is outside the bounds of the image.");

                // Get the color of the pixel at the specified point
                Color pixelColor = image.GetPixel(point.X, point.Y);
                // Console.WriteLine($"[{point.X}, {point.Y}] #{pixelColor.Name}");

                // Convert the color to HSV
                float hue = pixelColor.GetHue();
                float saturation = pixelColor.GetSaturation();
                float brightness = pixelColor.GetBrightness();

                // Define the range for the color orange
                const float orangeHueMin = 1f; // Minimum hue for orange
                const float orangeHueMax = 120f; // Maximum hue for orange

                // Check if the hue falls within the range of orange and has sufficient saturation and brightness
                bool isOrange = (hue >= orangeHueMin && hue <= orangeHueMax) &&
                                (saturation >= 0.5f) && // Adjust saturation threshold as needed
                                (brightness >= 0.3f);  // Adjust brightness threshold as needed

                return isOrange;
            }
        }
    }
}
