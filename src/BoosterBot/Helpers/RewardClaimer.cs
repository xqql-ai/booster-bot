using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace BoosterBot.Helpers
{
    internal sealed class RewardClaimer
    {
        private readonly BotConfig _config;
        private readonly GameUtilities _game;

        // 1920x1080 reference coordinates (effective vertical game canvas: X 554..1366, center X = 960)
        private const int RefCenterX = 960;
        private const int RefHeight = 1080;

        private const int DismissX = 200;
        private const int DismissY = 540;

        private const int MainMissionsX = 1105;
        private const int MainMissionsY = 95;

        private const int MainSeasonPassX = 815;
        private const int MainSeasonPassY = 95;

        private const int MainShopX = 640;
        private const int MainShopY = 1005;

        private const int BottomMainX = 960;
        private const int BottomMainY = 1015;

        private const int ModalCloseX = 960;
        private const int ModalCloseY = 1026;

        private const int ShopCreditsAnchorX = 858;
        private const int ShopCreditsAnchorY = 147;

        private const int ShopFreeCreditsClickX = 800;
        private const int ShopFreeCreditsClickY = 520;

        private static readonly int[] WeeklyChestCenterXs = { 782, 877, 972, 1067, 1162 };
        private const int WeeklyChestCenterY = 258;

        // Calibrated thresholds from 1920x1080 EN reference captures
        private const int RedBadgeMinPixels = 50;
        // Season Pass red badge sits on the LEFT side of the SEASON PASS button (calibrated: X=729..751, Y=72..95 -> 198px vs 0px)
        private static readonly Box1080 SeasonPassRedBadgeBox = new Box1080(718, 66, 765, 108);
        private const double CloseXRedRatioMin = 0.25;
        private const double CloseXWhiteRatioMin = 0.03;

        private const double MissionTopGlowMin = 0.25;
        private const double MissionBottomGlowMin = 0.18;
        private const int MaxDailyMissionClaims = 6;

        private const double WeeklyBarCyanLockedMax = 0.20;
        private const double WeeklyWhiteLockMin = 0.045;

        private const double ShopCreditsAnchorCyanMin = 0.08;
        private const double ShopCreditsCardCyanMin = 0.08;
        private const double ShopCooldownRedRatioMin = 0.20;

        private const double SeasonPassGlowMin = 0.09;
        private const double SeasonPassBottomGlowMin = 0.08;
        private const int SeasonPassPadlockWhiteMax = 180;
        private const int MaxSeasonPassClaims = 5;

        private enum ClaimScreen
        {
            MainMenu,
            Missions,
            Shop,
            SeasonPass,
            DismissOverlay
        }

        private readonly struct Box1080
        {
            public readonly int Left;
            public readonly int Top;
            public readonly int Right;
            public readonly int Bottom;

            public Box1080(int left, int top, int right, int bottom)
            {
                Left = left;
                Top = top;
                Right = right;
                Bottom = bottom;
            }
        }

        private readonly struct RgbFrame
        {
            public readonly int Width;
            public readonly int Height;
            public readonly int Stride;
            public readonly byte[] Bgra;

            public RgbFrame(int width, int height, int stride, byte[] bgra)
            {
                Width = width;
                Height = height;
                Stride = stride;
                Bgra = bgra;
            }

            public int MapX(int x1080)
            {
                double scaleY = Height / (double)RefHeight;
                int mapped = (int)Math.Round(Width / 2.0 + (x1080 - RefCenterX) * scaleY);
                return Math.Clamp(mapped, 0, Width - 1);
            }

            public int MapY(int y1080)
            {
                double scaleY = Height / (double)RefHeight;
                int mapped = (int)Math.Round(y1080 * scaleY);
                return Math.Clamp(mapped, 0, Height - 1);
            }

            public (int Matches, int Total, double Ratio) CountMatchingPixels(Box1080 box, Func<byte, byte, byte, bool> predicate)
            {
                int x1 = MapX(box.Left);
                int x2 = MapX(box.Right);
                int y1 = MapY(box.Top);
                int y2 = MapY(box.Bottom);

                if (x2 <= x1 || y2 <= y1)
                    return (0, 0, 0.0);

                int matches = 0;
                int total = 0;

                for (int y = y1; y < y2; y++)
                {
                    int rowOffset = y * Stride;
                    for (int x = x1; x < x2; x++)
                    {
                        int idx = rowOffset + (x * 4);
                        byte b = Bgra[idx];
                        byte g = Bgra[idx + 1];
                        byte r = Bgra[idx + 2];
                        if (predicate(r, g, b))
                            matches++;
                        total++;
                    }
                }

                double ratio = total > 0 ? (double)matches / total : 0.0;
                return (matches, total, ratio);
            }
        }

        public RewardClaimer(BotConfig config, GameUtilities game)
        {
            _config = config;
            _game = game;
        }

        /// <summary>
        /// Runs the configured daily reward claim sequence starting from the main menu.
        /// Returns true if the claim cycle was executed, or false if skipped before running.
        /// </summary>
        public bool TryClaimAll()
        {
            if (!_config.AutoClaimRewards)
                return false;

            WaitIfPaused();

            if (!IsOnMainMenu())
            {
                Log("Skipped reward claim cycle: game is not currently on the main menu.");
                return false;
            }

            Log($"Starting auto-claim cycle (interval={_config.ClaimIntervalMinutes}m, daily={_config.ClaimDailyMissions}, weekly={_config.ClaimWeeklyChests}, shop={_config.ClaimShopFreeCredits}, seasonPass={_config.ClaimSeasonPass}).");

            int dailyClaimed = 0;
            int weeklyTapped = 0;
            bool shopClaimed = false;
            int seasonPassClaimed = 0;

            try
            {
                var mainFrame = CaptureFrame();
                int missionsBadge = CountNotificationRed(mainFrame, new Box1080(1155, 68, 1202, 106));
                int shopBadge = CountNotificationRed(mainFrame, new Box1080(690, 955, 735, 1000));
                int seasonPassBadge = CountNotificationRed(mainFrame, SeasonPassRedBadgeBox);
                Log($"Main menu badges -> MissionsRedPx={missionsBadge}, ShopRedPx={shopBadge}, SeasonPassRedPx={seasonPassBadge}.");
            }
            catch (Exception ex)
            {
                Log($"Main menu badge pre-scan failed (continuing safely): {ex.Message}");
            }

            if (_config.ClaimDailyMissions || _config.ClaimWeeklyChests)
            {
                try
                {
                    (dailyClaimed, weeklyTapped) = ClaimMissionsAndWeeklyChests();
                }
                catch (Exception ex)
                {
                    Log($"Missions/Weekly step error: {ex.Message}");
                }
                finally
                {
                    EnsureOnMainMenu("after Missions");
                }
            }

            if (_config.ClaimShopFreeCredits)
            {
                try
                {
                    shopClaimed = ClaimShopFreeCredits();
                }
                catch (Exception ex)
                {
                    Log($"Shop Free Credits step error: {ex.Message}");
                }
                finally
                {
                    EnsureOnMainMenu("after Shop");
                }
            }

            if (_config.ClaimSeasonPass)
            {
                try
                {
                    seasonPassClaimed = ClaimSeasonPassFreeRewards();
                }
                catch (Exception ex)
                {
                    Log($"Season Pass step error: {ex.Message}");
                }
                finally
                {
                    EnsureOnMainMenu("after Season Pass");
                }
            }

            Log($"Auto-claim cycle finished: dailyClaimed={dailyClaimed}, weeklyChestsTapped={weeklyTapped}, shopCreditsClaimed={shopClaimed}, seasonPassClaimed={seasonPassClaimed}.");
            return true;
        }

        private (int DailyClaimed, int WeeklyTapped) ClaimMissionsAndWeeklyChests()
        {
            int dailyClaimed = 0;
            int weeklyTapped = 0;

            if (!EnsureOnMainMenu("before Missions"))
            {
                Log("Missions: not on main menu, skipping.");
                return (0, 0);
            }

            Click1080(MainMissionsX, MainMissionsY, ClaimScreen.MainMenu, "Open Missions");
            SleepWithPauseCheck(1800);

            var frame = CaptureFrame();
            if (!HasCloseXButton(frame))
            {
                Log("Missions modal not confirmed on first click; retrying Missions button once.");
                Click1080(MainMissionsX, MainMissionsY, ClaimScreen.MainMenu, "Open Missions (retry)");
                SleepWithPauseCheck(1800);
                frame = CaptureFrame();
                if (!HasCloseXButton(frame))
                {
                    Log("Missions modal still not confirmed (Close X not detected); aborting Missions step safely.");
                    return (0, 0);
                }
            }

            // A1. Claim completed Daily Missions (bright cyan glowing cards in Y: 445..930)
            if (_config.ClaimDailyMissions)
            {
                for (int iteration = 1; iteration <= MaxDailyMissionClaims; iteration++)
                {
                    WaitIfPaused();
                    frame = CaptureFrame();
                    if (!HasCloseXButton(frame))
                    {
                        Log("Missions modal no longer open during daily scan; stopping daily mission loop.");
                        break;
                    }

                    var candidate = FindBestClaimableMission(frame);
                    if (!candidate.Found)
                    {
                        Log($"Daily Missions scan #{iteration}: no claimable card detected (bestTop={candidate.TopGlow:P1}, bestBot={candidate.BottomGlow:P1}).");
                        break;
                    }

                    int clickY = Math.Clamp(candidate.CenterY, 455, 920);
                    Log($"Daily Missions scan #{iteration}: claiming card at (960, {clickY}) [topY={candidate.TopY}, topGlow={candidate.TopGlow:P1}, botGlow={candidate.BottomGlow:P1}].");

                    Click1080(RefCenterX, clickY, ClaimScreen.Missions, $"Claim Daily Mission #{iteration}");
                    dailyClaimed++;
                    SleepWithPauseCheck(1500);

                    DismissRewardPopup($"Dismiss Daily Mission #{iteration} reward");
                    SleepWithPauseCheck(600);
                }
            }

            // A2. Claim unlocked Weekly Challenge chests (Y = 258, strictly < 300)
            if (_config.ClaimWeeklyChests)
            {
                WaitIfPaused();
                frame = CaptureFrame();
                if (HasCloseXButton(frame))
                {
                    for (int i = 0; i < WeeklyChestCenterXs.Length; i++)
                    {
                        WaitIfPaused();
                        int cx = WeeklyChestCenterXs[i];

                        // Measure left progress bar fill and padlock white pixels inside chest icon
                        var barStats = frame.CountMatchingPixels(
                            new Box1080(cx - 52, 238, cx - 32, 252),
                            IsWeeklyBarCyan);
                        var lockStats = frame.CountMatchingPixels(
                            new Box1080(cx - 28, 218, cx + 28, 272),
                            IsPureWhite);

                        bool clearlyLocked = barStats.Ratio < WeeklyBarCyanLockedMax && lockStats.Ratio >= WeeklyWhiteLockMin;
                        if (clearlyLocked)
                        {
                            Log($"Weekly Chest #{i + 1} (X={cx}): locked (barCyan={barStats.Ratio:P1}, lockWhite={lockStats.Ratio:P1}), skipping.");
                            continue;
                        }

                        Log($"Weekly Chest #{i + 1} (X={cx}): reached/unlocked (barCyan={barStats.Ratio:P1}, lockWhite={lockStats.Ratio:P1}), tapping ({cx}, {WeeklyChestCenterY}).");
                        Click1080(cx, WeeklyChestCenterY, ClaimScreen.Missions, $"Tap Weekly Chest #{i + 1}");
                        weeklyTapped++;
                        SleepWithPauseCheck(1000);

                        DismissRewardPopup($"Dismiss Weekly Chest #{i + 1} popup");
                        SleepWithPauseCheck(400);

                        frame = CaptureFrame();
                        if (!HasCloseXButton(frame))
                        {
                            Log("Missions modal closed unexpectedly during weekly chests; stopping.");
                            break;
                        }
                    }
                }
            }

            // A3. Close Missions modal via bottom red X
            frame = CaptureFrame();
            if (HasCloseXButton(frame))
            {
                Click1080(ModalCloseX, ModalCloseY, ClaimScreen.Missions, "Close Missions modal");
                SleepWithPauseCheck(1500);
            }

            return (dailyClaimed, weeklyTapped);
        }

        private bool ClaimShopFreeCredits()
        {
            if (!EnsureOnMainMenu("before Shop"))
            {
                Log("Shop: not on main menu, skipping.");
                return false;
            }

            Click1080(MainShopX, MainShopY, ClaimScreen.MainMenu, "Open Shop");
            SleepWithPauseCheck(1800);

            Click1080(ShopCreditsAnchorX, ShopCreditsAnchorY, ClaimScreen.Shop, "Jump to Shop Credits section");
            SleepWithPauseCheck(1500);

            var frame = CaptureFrame();
            var (creditsConfirmed, anchorCyan, cardCyan) = VerifyShopCreditsSection(frame);
            if (!creditsConfirmed)
            {
                Log($"Shop Credits section not confirmed on first jump (anchorCyan={anchorCyan:P1}, cardCyan={cardCyan:P1}); retrying anchor click once.");
                Click1080(ShopCreditsAnchorX, ShopCreditsAnchorY, ClaimScreen.Shop, "Jump to Shop Credits section (retry)");
                SleepWithPauseCheck(1500);

                frame = CaptureFrame();
                (creditsConfirmed, anchorCyan, cardCyan) = VerifyShopCreditsSection(frame);
            }

            bool claimed = false;
            if (!creditsConfirmed)
            {
                Log($"Shop Credits section could not be confirmed (anchorCyan={anchorCyan:P1}, cardCyan={cardCyan:P1}); skipping click to avoid paid offers.");
            }
            else
            {
                var redStats = frame.CountMatchingPixels(
                    new Box1080(745, 490, 855, 545),
                    IsShopCooldownRed);

                Log($"Shop Credits verified (anchorCyan={anchorCyan:P1}, cardCyan={cardCyan:P1}); 25 Free Credits button cooldownRed={redStats.Ratio:P1}.");

                if (redStats.Ratio >= ShopCooldownRedRatioMin)
                {
                    Log($"Shop 25 Free Credits is on cooldown (redRatio={redStats.Ratio:P1} >= {ShopCooldownRedRatioMin:P0}); skipping.");
                }
                else
                {
                    Log($"Shop 25 Free Credits is available (redRatio={redStats.Ratio:P1} < {ShopCooldownRedRatioMin:P0}); clicking ({ShopFreeCreditsClickX}, {ShopFreeCreditsClickY}).");
                    Click1080(ShopFreeCreditsClickX, ShopFreeCreditsClickY, ClaimScreen.Shop, "Claim Shop 25 Free Credits");
                    claimed = true;
                    SleepWithPauseCheck(2000);

                    DismissRewardPopup("Dismiss Shop 25 Free Credits popup");
                    SleepWithPauseCheck(500);
                }
            }

            Click1080(BottomMainX, BottomMainY, ClaimScreen.Shop, "Return to Main Menu from Shop");
            SleepWithPauseCheck(1500);

            return claimed;
        }

        private int ClaimSeasonPassFreeRewards()
        {
            if (!EnsureOnMainMenu("before Season Pass"))
            {
                Log("Season Pass: not on main menu, skipping.");
                return 0;
            }

            // Re-check Season Pass red dot on Main Menu (Missions/Weekly XP may have just unlocked a tier)
            var mainFrame = CaptureFrame();
            int spRedPx = CountNotificationRed(mainFrame, SeasonPassRedBadgeBox);
            if (spRedPx < RedBadgeMinPixels)
            {
                Log($"Season Pass: no red notification badge detected (redPx={spRedPx} < {RedBadgeMinPixels}); skipping without entering.");
                return 0;
            }

            Log($"Season Pass: red notification badge detected (redPx={spRedPx} >= {RedBadgeMinPixels}); entering Season Pass.");
            Click1080(MainSeasonPassX, MainSeasonPassY, ClaimScreen.MainMenu, "Open Season Pass");
            SleepWithPauseCheck(1800);

            var frame = CaptureFrame();
            if (!HasCloseXButton(frame))
            {
                Log("Season Pass modal not confirmed (Close X not detected); aborting Season Pass step safely.");
                return 0;
            }

            int claimed = 0;
            for (int iteration = 1; iteration <= MaxSeasonPassClaims; iteration++)
            {
                WaitIfPaused();
                frame = CaptureFrame();
                if (!HasCloseXButton(frame))
                {
                    Log("Season Pass modal closed unexpectedly; stopping Season Pass claim loop.");
                    break;
                }

                var candidate = FindBestSeasonPassFreeCell(frame);
                if (!candidate.Found)
                {
                    Log($"Season Pass scan #{iteration}: no unlocked highlighted free cell detected on right track (bestGlow={candidate.CyanGlow:P1}, bestBot={candidate.BottomGlow:P1}, lockWhitePx={candidate.LockWhitePx}).");
                    break;
                }

                int clickY = Math.Clamp(candidate.CenterY, 195, 935);
                Log($"Season Pass scan #{iteration}: claiming free track reward at (1240, {clickY}) [topY={candidate.TopY}, cyanGlow={candidate.CyanGlow:P1}, botGlow={candidate.BottomGlow:P1}, lockWhitePx={candidate.LockWhitePx}].");

                Click1080(1240, clickY, ClaimScreen.SeasonPass, $"Claim Season Pass free reward #{iteration}");
                claimed++;
                SleepWithPauseCheck(1800);

                DismissRewardPopup($"Dismiss Season Pass reward #{iteration}");
                SleepWithPauseCheck(600);
            }

            frame = CaptureFrame();
            if (HasCloseXButton(frame))
            {
                Click1080(ModalCloseX, ModalCloseY, ClaimScreen.SeasonPass, "Close Season Pass modal");
                SleepWithPauseCheck(1500);
            }

            return claimed;
        }

        private (bool Found, int TopY, int CenterY, double TopGlow, double BottomGlow) FindBestClaimableMission(RgbFrame frame)
        {
            bool found = false;
            int bestTopY = 0;
            double bestScore = -1.0;
            double bestTopGlow = 0.0;
            double bestBotGlow = 0.0;

            double maxObservedTop = 0.0;
            double maxObservedBot = 0.0;

            // Scan strictly below the 120 Gold Refill button (Y: 330..388) inside the mission list (Y: 445..930)
            for (int y = 445; y <= 832; y += 4)
            {
                var topStats = frame.CountMatchingPixels(new Box1080(760, y, 1160, y + 12), IsMissionBrightCyan);
                var botStats = frame.CountMatchingPixels(new Box1080(760, y + 78, 1160, y + 100), IsMissionBrightCyan);

                if (topStats.Ratio > maxObservedTop) maxObservedTop = topStats.Ratio;
                if (botStats.Ratio > maxObservedBot) maxObservedBot = botStats.Ratio;

                if (topStats.Ratio >= MissionTopGlowMin && botStats.Ratio >= MissionBottomGlowMin)
                {
                    double score = topStats.Ratio + botStats.Ratio;
                    if (score > bestScore)
                    {
                        found = true;
                        bestScore = score;
                        bestTopY = y;
                        bestTopGlow = topStats.Ratio;
                        bestBotGlow = botStats.Ratio;
                    }
                }
            }

            if (!found)
                return (false, 0, 0, maxObservedTop, maxObservedBot);

            return (true, bestTopY, bestTopY + 49, bestTopGlow, bestBotGlow);
        }

        private (bool Found, int TopY, int CenterY, double CyanGlow, double BottomGlow, int LockWhitePx) FindBestSeasonPassFreeCell(RgbFrame frame)
        {
            bool found = false;
            int bestTopY = 0;
            double bestScore = -1.0;
            double bestCyanGlow = 0.0;
            double bestBotGlow = 0.0;
            int bestLockWhite = 0;

            double maxCyan = 0.0;
            double maxBot = 0.0;
            int maxCyanLockWhite = 0;

            // Scan ONLY right reward track (X: 1120..1355, Y: 180..950); strictly avoid left side (X < 1080)
            for (int y = 180; y <= 830; y += 10)
            {
                var glowStats = frame.CountMatchingPixels(new Box1080(1120, y, 1355, y + 120), IsSeasonPassCyanGlow);
                var botStats = frame.CountMatchingPixels(new Box1080(1120, y + 98, 1355, y + 120), IsSeasonPassCyanGlow);
                var lockStats = frame.CountMatchingPixels(new Box1080(1135, y + 60, 1190, y + 120), IsPureWhite);

                if (glowStats.Ratio > maxCyan)
                {
                    maxCyan = glowStats.Ratio;
                    maxBot = botStats.Ratio;
                    maxCyanLockWhite = lockStats.Matches;
                }

                if (glowStats.Ratio >= SeasonPassGlowMin &&
                    botStats.Ratio >= SeasonPassBottomGlowMin &&
                    lockStats.Matches < SeasonPassPadlockWhiteMax)
                {
                    double score = glowStats.Ratio + botStats.Ratio;
                    if (score > bestScore)
                    {
                        found = true;
                        bestScore = score;
                        bestTopY = y;
                        bestCyanGlow = glowStats.Ratio;
                        bestBotGlow = botStats.Ratio;
                        bestLockWhite = lockStats.Matches;
                    }
                }
            }

            if (!found)
                return (false, 0, 0, maxCyan, maxBot, maxCyanLockWhite);

            return (true, bestTopY, bestTopY + 60, bestCyanGlow, bestBotGlow, bestLockWhite);
        }

        private (bool Confirmed, double AnchorCyan, double CardCyan) VerifyShopCreditsSection(RgbFrame frame)
        {
            var anchorStats = frame.CountMatchingPixels(new Box1080(835, 125, 882, 170), IsShopCreditsCyan);
            var cardStats = frame.CountMatchingPixels(new Box1080(740, 360, 860, 485), IsShopCreditsCyan);
            bool confirmed = anchorStats.Ratio >= ShopCreditsAnchorCyanMin && cardStats.Ratio >= ShopCreditsCardCyanMin;
            return (confirmed, anchorStats.Ratio, cardStats.Ratio);
        }

        private bool HasCloseXButton(RgbFrame frame)
        {
            var box = new Box1080(926, 998, 994, 1054);
            var redStats = frame.CountMatchingPixels(box, IsCloseXRed);
            var whiteStats = frame.CountMatchingPixels(box, IsPureWhite);
            return redStats.Ratio >= CloseXRedRatioMin && whiteStats.Ratio >= CloseXWhiteRatioMin;
        }

        private static int CountNotificationRed(RgbFrame frame, Box1080 box)
        {
            return frame.CountMatchingPixels(box, IsNotificationRed).Matches;
        }

        private bool IsOnMainMenu()
        {
            _config.GetWindowPositions();
            return _game.CanIdentifyMainMenu().IsMatch;
        }

        private bool EnsureOnMainMenu(string stage)
        {
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                WaitIfPaused();
                if (IsOnMainMenu())
                    return true;

                Log($"Recovering to main menu ({stage}, attempt {attempt}/3).");

                try
                {
                    var frame = CaptureFrame();
                    if (HasCloseXButton(frame))
                    {
                        Click1080(ModalCloseX, ModalCloseY, ClaimScreen.Missions, "Recovery close modal X");
                        SleepWithPauseCheck(1200);
                        if (IsOnMainMenu())
                            return true;
                    }
                }
                catch (Exception ex)
                {
                    Log($"Recovery modal check warning: {ex.Message}");
                }

                DismissRewardPopup("Recovery dismiss overlay");
                SleepWithPauseCheck(400);

                Click1080(BottomMainX, BottomMainY, ClaimScreen.MainMenu, "Recovery click MAIN tab");
                SleepWithPauseCheck(1500);
            }

            bool onMenu = IsOnMainMenu();
            if (!onMenu)
                Log($"Warning: could not confirm main menu ({stage}).");
            return onMenu;
        }

        private void DismissRewardPopup(string reason)
        {
            Click1080(DismissX, DismissY, ClaimScreen.DismissOverlay, reason);
        }

        private void Click1080(int x1080, int y1080, ClaimScreen screen, string reason)
        {
            WaitIfPaused();
            AssertSafeClickTarget(x1080, y1080, screen, reason);

            _config.Window = SystemUtilities.GetGameWindowLocation();
            int winW = _config.Window.Right - _config.Window.Left;
            int winH = _config.Window.Bottom - _config.Window.Top;
            if (winW <= 0 || winH <= 0)
                throw new InvalidOperationException($"Invalid game window dimensions: {winW}x{winH}");

            double winScaleY = winH / (double)RefHeight;
            int sx = _config.Window.Left + (int)Math.Round(winW / 2.0 + (x1080 - RefCenterX) * winScaleY);
            int sy = _config.Window.Top + (int)Math.Round(y1080 * winScaleY);

            if (screen == ClaimScreen.DismissOverlay)
                sx = Math.Max(_config.Window.Left + 10, sx);

            sx = Math.Clamp(sx, _config.Window.Left + 5, _config.Window.Right - 5);
            sy = Math.Clamp(sy, _config.Window.Top + 5, _config.Window.Bottom - 5);

            Log($"Click [{screen}] {reason}: ref=({x1080},{y1080}) -> screen=({sx},{sy})");
            SystemUtilities.Click(sx, sy);
        }

        private static void AssertSafeClickTarget(int x1080, int y1080, ClaimScreen screen, string reason)
        {
            switch (screen)
            {
                case ClaimScreen.Missions:
                    // Strictly forbid Refill Missions 120 Gold button (X: 1030..1190, Y: 330..388, with safety margin)
                    if (x1080 >= 1015 && x1080 <= 1210 && y1080 >= 310 && y1080 <= 410)
                        throw new InvalidOperationException($"Blocked unsafe Missions click inside 120 Gold Refill zone: ({x1080},{y1080}) [{reason}]");

                    bool inWeeklyBand = y1080 >= 220 && y1080 <= 290;
                    bool inDailyBand = y1080 >= 445 && y1080 <= 930;
                    bool inCloseX = x1080 >= 930 && x1080 <= 990 && y1080 >= 1000 && y1080 <= 1055;
                    if (!inWeeklyBand && !inDailyBand && !inCloseX)
                        throw new InvalidOperationException($"Blocked out-of-bounds Missions click: ({x1080},{y1080}) [{reason}]");
                    break;

                case ClaimScreen.Shop:
                    // Strictly allow only: Credits shortcut anchor, 25 Free Credits button (X: 750..850, Y: 495..540), or bottom MAIN tab.
                    // Blocks 400 Gold (X: 900..1030), 1200 Gold (X: 1060..1190), and $4.99+ (Y > 700).
                    bool inCreditsAnchor = x1080 >= 835 && x1080 <= 885 && y1080 >= 125 && y1080 <= 170;
                    bool inFreeCreditsBtn = x1080 >= 750 && x1080 <= 850 && y1080 >= 495 && y1080 <= 540;
                    bool inMainNav = x1080 >= 910 && x1080 <= 1010 && y1080 >= 985 && y1080 <= 1055;
                    if (!inCreditsAnchor && !inFreeCreditsBtn && !inMainNav)
                        throw new InvalidOperationException($"Blocked unsafe Shop click outside whitelisted zones: ({x1080},{y1080}) [{reason}]");
                    break;

                case ClaimScreen.SeasonPass:
                    // Strictly forbid left panel (X < 1080, contains $9.99 Get Premium!)
                    bool inRightTrack = x1080 >= 1100 && x1080 <= 1360 && y1080 >= 180 && y1080 <= 950;
                    bool inSpCloseX = x1080 >= 930 && x1080 <= 990 && y1080 >= 1000 && y1080 <= 1055;
                    if (!inRightTrack && !inSpCloseX)
                        throw new InvalidOperationException($"Blocked unsafe Season Pass click outside right track/close X: ({x1080},{y1080}) [{reason}]");
                    break;

                case ClaimScreen.DismissOverlay:
                    if (x1080 > 350)
                        throw new InvalidOperationException($"Blocked unsafe dismiss click inside game canvas: ({x1080},{y1080}) [{reason}]");
                    break;

                case ClaimScreen.MainMenu:
                    break;
            }
        }

        private RgbFrame CaptureFrame()
        {
            _config.Window = SystemUtilities.GetGameWindowLocation();
            int winW = _config.Window.Right - _config.Window.Left;
            int winH = _config.Window.Bottom - _config.Window.Top;
            int capW = (int)Math.Round(winW * _config.Scaling);
            int capH = (int)Math.Round(winH * _config.Scaling);
            int capLeft = (int)Math.Round(_config.Window.Left * _config.Scaling);
            int capTop = (int)Math.Round(_config.Window.Top * _config.Scaling);

            if (capW <= 0 || capH <= 0)
                throw new InvalidOperationException($"Invalid screencap dimensions: {capW}x{capH}");

            using var bitmap = new Bitmap(capW, capH, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.CopyFromScreen(capLeft, capTop, 0, 0, bitmap.Size, CopyPixelOperation.SourceCopy);
            }

            var lockRect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
            BitmapData data = bitmap.LockBits(lockRect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int byteCount = Math.Abs(data.Stride) * data.Height;
                byte[] buffer = new byte[byteCount];
                Marshal.Copy(data.Scan0, buffer, 0, byteCount);
                return new RgbFrame(bitmap.Width, bitmap.Height, data.Stride, buffer);
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
        }

        private void SleepWithPauseCheck(int totalMs)
        {
            int elapsed = 0;
            while (elapsed < totalMs)
            {
                WaitIfPaused();
                int step = Math.Min(100, totalMs - elapsed);
                Thread.Sleep(step);
                elapsed += step;
            }
            WaitIfPaused();
        }

        private void WaitIfPaused()
        {
            if (!HotkeyManager.IsPaused)
                return;

            Logger.Log(_config.Localizer, "Log_BotPaused", _config.LogPath);
            while (HotkeyManager.IsPaused)
                Thread.Sleep(100);
            Logger.Log(_config.Localizer, "Log_BotResuming", _config.LogPath);
        }

        private void Log(string message)
        {
            Logger.Log(_config.Localizer, $"[RewardClaimer] {message}", _config.LogPath, directWrite: true);
        }

        // Pixel color predicates calibrated on 1920x1080 real captures
        private static bool IsNotificationRed(byte r, byte g, byte b)
            => r >= 205 && g <= 75 && b <= 75 && (r - g) >= 130 && (r - b) >= 130;

        private static bool IsCloseXRed(byte r, byte g, byte b)
            => r >= 100 && (r - g) >= 55 && (r - b) >= 50;

        private static bool IsPureWhite(byte r, byte g, byte b)
            => r >= 220 && g >= 220 && b >= 220;

        private static bool IsMissionBrightCyan(byte r, byte g, byte b)
            => b >= 200 && g >= 160 && (b - r) >= 80;

        private static bool IsWeeklyBarCyan(byte r, byte g, byte b)
            => b >= 180 && g >= 150 && (b - r) >= 60;

        private static bool IsShopCreditsCyan(byte r, byte g, byte b)
            => b >= 180 && g >= 150 && (b - r) >= 40;

        private static bool IsShopCooldownRed(byte r, byte g, byte b)
            => r >= 150 && (r - g) >= 70 && (r - b) >= 50;

        private static bool IsSeasonPassCyanGlow(byte r, byte g, byte b)
            => b >= 190 && g >= 145 && (b - r) >= 60;
    }
}
