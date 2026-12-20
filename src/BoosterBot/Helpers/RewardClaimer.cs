using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace BoosterBot.Helpers
{
    internal sealed class RewardClaimer
    {
        private readonly BotConfig _config;
        private readonly GameUtilities _game;
        private readonly WindowsOcrHelper _ocr;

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

        private const int MainAllianceX = 1280;
        private const int MainAllianceY = 1005;

        private const int MainInboxX = 1180;
        private const int MainInboxY = 46;

        private const int InboxTabX = 688;
        private const int InboxTabY = 92;

        private const int BottomMainX = 960;
        private const int BottomMainY = 1015;

        private const int ModalCloseX = 960;
        private const int ModalCloseY = 1021;

        private const int ShopCreditsAnchorX = 858;
        private const int ShopCreditsAnchorY = 147;

        private const int ShopFreeCreditsClickX = 800;
        private const int ShopFreeCreditsClickY = 520;

        private const int AllianceSeeAllX = 1150;
        private const int AllianceSeeAllY = 272;

        private const int AlliancePersonalRewardsX = 832;
        private const int AlliancePersonalRewardsY = 730;

        private const int AllianceGroupRewardsX = 1087;
        private const int AllianceGroupRewardsY = 730;

        private const int BountyDetailActionX = 960;
        private const int BountyDetailActionY = 880;

        private static readonly int[] WeeklyChestCenterXs = { 782, 877, 972, 1067, 1162 };
        private const int WeeklyChestCenterY = 258;

        // Top Missions modal tabs (Tab 1 = Daily calendar, Tab 2 = Season Bonus Challenge, Tabs 3..7 = Chapters 1..5)
        private static readonly int[] MissionTabCenterXs = { 746, 817, 888, 959, 1030, 1101, 1172 };
        private const int MissionTabCenterY = 97;

        // Alliance Bounty Board: 3 active slots (top) + 2x4 available grid (bottom)
        private static readonly (Box1080 Box, int ClickX, int ClickY)[] ActiveBountySlots =
        {
            (new Box1080(722, 125, 875, 400), 798, 265),
            (new Box1080(885, 125, 1038, 400), 961, 265),
            (new Box1080(1048, 125, 1200, 400), 1124, 265)
        };

        private static readonly (int Left, int Right, int CenterX)[] AvailableBountyCols =
        {
            (722, 838, 780),
            (842, 958, 900),
            (962, 1078, 1020),
            (1082, 1198, 1140)
        };

        private static readonly (int Top, int Bottom, int CardCenterY, int GrabBtnY)[] AvailableBountyRows =
        {
            (420, 660, 530, 638),
            (675, 915, 780, 890)
        };

        // Calibrated thresholds from 1920x1080 EN reference captures
        private const int RedBadgeMinPixels = 50;
        private const double CloseXRedRatioMin = 0.25;
        private const double CloseXWhiteRatioMin = 0.03;

        private const double MissionTopGlowMin = 0.25;
        private const double MissionBottomGlowMin = 0.18;
        private const int MaxDailyMissionClaims = 6;

        private const double SeasonMissionTopGlowMin = 0.25;
        private const double SeasonMissionBottomGlowMin = 0.18;
        private const int MaxSeasonMissionClaimsPerTab = 6;

        private const double WeeklyBarCyanLockedMax = 0.20;
        private const double WeeklyWhiteLockMin = 0.045;

        private const double ShopCreditsAnchorCyanMin = 0.08;
        private const double ShopCreditsCardCyanMin = 0.08;
        private const double ShopCooldownRedRatioMin = 0.20;

        private const double SeasonPassGlowMin = 0.25;
        private const double SeasonPassTopGlowMin = 0.25;
        private const double SeasonPassBottomGlowMin = 0.25;
        private const int SeasonPassPadlockWhiteMax = 75;
        private const int MaxSeasonPassClaims = 10;
        private const int MaxSeasonPassScrollPages = 3;
        private const int SeasonPassScrollX = 1240;
        private const int SeasonPassScrollY = 560;
        private const int SeasonPassDismissX = 1160;
        private const int SeasonPassDismissY = 950;
        private const int SeasonPassScrollNotchesPerPage = 5;
        private const int MouseWheelDeltaDown = -120;

        private const int MaxActiveBounties = 3;
        private const int MaxAllianceRewardClaimsPerModal = 5;
        private const int InboxBadgeMinPixels = 40;
        private const int MaxInboxMailClaims = 10;

        private static readonly Regex ProgressFractionRegex = new(@"(\d+)\s*/\s*(\d+)", RegexOptions.Compiled);
        private static readonly Regex PointsRegex = new(@"(\d+)\s*p[o0a]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private enum ClaimScreen
        {
            MainMenu,
            Missions,
            SeasonMissions,
            Shop,
            SeasonPass,
            Alliance,
            AllianceBountyBoard,
            AllianceRewards,
            Inbox,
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

        private readonly struct BountyEvaluation
        {
            public readonly bool Eligible;
            public readonly int Priority;
            public readonly int Points;
            public readonly string Reason;

            public BountyEvaluation(bool eligible, int priority, int points, string reason)
            {
                Eligible = eligible;
                Priority = priority;
                Points = points;
                Reason = reason;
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

            public int ToRefX(int frameX)
            {
                double scaleY = Height / (double)RefHeight;
                if (scaleY <= 0) return RefCenterX;
                return (int)Math.Round(RefCenterX + (frameX - Width / 2.0) / scaleY);
            }

            public int ToRefY(int frameY)
            {
                double scaleY = Height / (double)RefHeight;
                if (scaleY <= 0) return 0;
                return (int)Math.Round(frameY / scaleY);
            }

            public Rectangle ToPixelRect(Box1080 box)
            {
                int x1 = MapX(box.Left);
                int y1 = MapY(box.Top);
                int x2 = MapX(box.Right);
                int y2 = MapY(box.Bottom);
                return new Rectangle(x1, y1, Math.Max(1, x2 - x1), Math.Max(1, y2 - y1));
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
            _ocr = new WindowsOcrHelper();
        }

        /// <summary>
        /// Runs the configured daily reward & alliance bounty claim sequence starting from the main menu.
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

            Log($"Starting auto-claim cycle (interval={_config.ClaimIntervalMinutes}m, daily={_config.ClaimDailyMissions}, weekly={_config.ClaimWeeklyChests}, seasonMissions={_config.ClaimSeasonMissions}, shop={_config.ClaimShopFreeCredits}, seasonPass={_config.ClaimSeasonPass}, allianceBounties={_config.ClaimAllianceBounties}, allianceRewards={_config.ClaimAllianceRewards}, inbox={_config.ClaimInboxRewards}, winOcr={_ocr.IsAvailable}).");

            int dailyClaimed = 0;
            int weeklyTapped = 0;
            int seasonMissionsClaimed = 0;
            bool shopClaimed = false;
            int seasonPassClaimed = 0;
            int allianceBountiesClaimed = 0;
            int allianceBountiesGrabbed = 0;
            int allianceRewardsClaimed = 0;
            int inboxClaimed = 0;

            try
            {
                var mainFrame = CaptureFrame();
                int missionsBadge = CountNotificationRed(mainFrame, new Box1080(1155, 68, 1202, 106));
                int shopBadge = CountNotificationRed(mainFrame, new Box1080(690, 955, 735, 1000));
                int seasonPassBadge = CountNotificationRed(mainFrame, new Box1080(720, 68, 770, 106));
                int allianceBadge = CountNotificationRed(mainFrame, new Box1080(1310, 930, 1366, 995));
                int inboxBadge = CountNotificationRed(mainFrame, new Box1080(1145, 22, 1205, 65));
                Log($"Main menu badges -> MissionsRedPx={missionsBadge}, ShopRedPx={shopBadge}, SeasonPassRedPx={seasonPassBadge}, AllianceRedPx={allianceBadge}, InboxRedPx={inboxBadge}.");
            }
            catch (Exception ex)
            {
                Log($"Main menu badge pre-scan failed (continuing safely): {ex.Message}");
            }

            if (_config.ClaimDailyMissions || _config.ClaimWeeklyChests || _config.ClaimSeasonMissions)
            {
                try
                {
                    (dailyClaimed, weeklyTapped, seasonMissionsClaimed) = ClaimMissionsAndWeeklyChests();
                }
                catch (Exception ex)
                {
                    Log($"Missions/Weekly/Season step error: {ex.Message}");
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

            if (_config.ClaimAllianceBounties || _config.ClaimAllianceRewards)
            {
                try
                {
                    (allianceBountiesClaimed, allianceBountiesGrabbed, allianceRewardsClaimed) = ClaimAllianceBountiesAndRewards();
                }
                catch (Exception ex)
                {
                    Log($"Alliance step error: {ex.Message}");
                }
                finally
                {
                    EnsureOnMainMenu("after Alliance");
                }
            }

            if (_config.ClaimInboxRewards)
            {
                try
                {
                    inboxClaimed = ClaimInboxRewards();
                }
                catch (Exception ex)
                {
                    Log($"Inbox step error: {ex.Message}");
                }
                finally
                {
                    EnsureOnMainMenu("after Inbox");
                }
            }

            Log($"Auto-claim cycle finished: dailyClaimed={dailyClaimed}, weeklyChestsTapped={weeklyTapped}, seasonMissionsClaimed={seasonMissionsClaimed}, shopCreditsClaimed={shopClaimed}, seasonPassClaimed={seasonPassClaimed}, allianceBountiesClaimed={allianceBountiesClaimed}, allianceBountiesGrabbed={allianceBountiesGrabbed}, allianceRewardsClaimed={allianceRewardsClaimed}, inboxClaimed={inboxClaimed}.");
            return true;
        }

        private (int DailyClaimed, int WeeklyTapped, int SeasonMissionsClaimed) ClaimMissionsAndWeeklyChests()
        {
            int dailyClaimed = 0;
            int weeklyTapped = 0;
            int seasonMissionsClaimed = 0;

            if (!EnsureOnMainMenu("before Missions"))
            {
                Log("Missions: not on main menu, skipping.");
                return (0, 0, 0);
            }

            Click1080(MainMissionsX, MainMissionsY, ClaimScreen.MainMenu, "Open Missions");
            SleepWithPauseCheck(1800);

            var frame = CaptureFrame();
            if (!TryFindCloseXButton(frame, out int closeY))
            {
                Log("Missions modal not confirmed on first click; retrying Missions button once.");
                Click1080(MainMissionsX, MainMissionsY, ClaimScreen.MainMenu, "Open Missions (retry)");
                SleepWithPauseCheck(1800);
                frame = CaptureFrame();
                if (!TryFindCloseXButton(frame, out closeY))
                {
                    Log("Missions modal still not confirmed (Close X not detected); aborting Missions step safely.");
                    return (0, 0, 0);
                }
            }

            // Explicitly switch to Tab 1 (Daily Missions calendar icon) because the game auto-lands
            // on a Season/Chapter tab when Tab 1 has no red badge while Tab 2+ has one.
            if (_config.ClaimDailyMissions || _config.ClaimWeeklyChests)
            {
                Click1080(MissionTabCenterXs[0], MissionTabCenterY, ClaimScreen.Missions, "Select Daily Missions Tab #1");
                SleepWithPauseCheck(1000);
            }

            // A1. Claim completed Daily Missions (bright cyan glowing cards in Y: 445..930)
            if (_config.ClaimDailyMissions)
            {
                for (int iteration = 1; iteration <= MaxDailyMissionClaims; iteration++)
                {
                    WaitIfPaused();
                    frame = CaptureFrame();
                    if (!TryFindCloseXButton(frame, out _))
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
                if (TryFindCloseXButton(frame, out _))
                {
                    for (int i = 0; i < WeeklyChestCenterXs.Length; i++)
                    {
                        WaitIfPaused();
                        int cx = WeeklyChestCenterXs[i];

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
                        if (!TryFindCloseXButton(frame, out _))
                        {
                            Log("Missions modal closed unexpectedly during weekly chests; stopping.");
                            break;
                        }
                    }
                }
            }

            // A3. Claim Season Missions & Chapter Tabs (Tab 2 ~ Tab 7) only when a tab has a red badge
            if (_config.ClaimSeasonMissions)
            {
                bool modalClosed = false;
                for (int tabIndex = 1; tabIndex < MissionTabCenterXs.Length && !modalClosed; tabIndex++)
                {
                    WaitIfPaused();
                    frame = CaptureFrame();
                    if (!TryFindCloseXButton(frame, out _))
                    {
                        Log("Missions modal no longer open before Season Missions tab scan; stopping.");
                        break;
                    }

                    int tabNumber = tabIndex + 1;
                    int tabX = MissionTabCenterXs[tabIndex];
                    int badgeRedPx = CountNotificationRed(frame, new Box1080(tabX + 8, 62, tabX + 42, 94));
                    if (badgeRedPx < RedBadgeMinPixels)
                    {
                        Log($"Season Missions Tab #{tabNumber} (X={tabX}): no red badge (redPx={badgeRedPx} < {RedBadgeMinPixels}), skipping.");
                        continue;
                    }

                    Log($"Season Missions Tab #{tabNumber} (X={tabX}): red badge detected (redPx={badgeRedPx} >= {RedBadgeMinPixels}), switching tab.");
                    Click1080(tabX, MissionTabCenterY, ClaimScreen.SeasonMissions, $"Open Season Missions Tab #{tabNumber}");
                    SleepWithPauseCheck(1200);

                    for (int iteration = 1; iteration <= MaxSeasonMissionClaimsPerTab; iteration++)
                    {
                        WaitIfPaused();
                        frame = CaptureFrame();
                        if (!TryFindCloseXButton(frame, out _))
                        {
                            Log($"Missions modal closed unexpectedly during Season Missions Tab #{tabNumber} scan; stopping.");
                            modalClosed = true;
                            break;
                        }

                        var candidate = FindBestClaimableSeasonMission(frame);
                        if (!candidate.Found)
                        {
                            Log($"Season Missions Tab #{tabNumber} scan #{iteration}: no claimable card detected (bestTop={candidate.TopGlow:P1}, bestBot={candidate.BottomGlow:P1}).");
                            break;
                        }

                        int clickY = Math.Clamp(candidate.CenterY, 195, 935);
                        Log($"Season Missions Tab #{tabNumber} scan #{iteration}: claiming card at (960, {clickY}) [topY={candidate.TopY}, topGlow={candidate.TopGlow:P1}, botGlow={candidate.BottomGlow:P1}].");

                        Click1080(RefCenterX, clickY, ClaimScreen.SeasonMissions, $"Claim Season Mission Tab #{tabNumber} #{iteration}");
                        seasonMissionsClaimed++;
                        SleepWithPauseCheck(1500);

                        DismissRewardPopup($"Dismiss Season Mission Tab #{tabNumber} #{iteration} reward");
                        SleepWithPauseCheck(600);
                    }
                }
            }

            // A4. Close Missions modal via bottom red X
            frame = CaptureFrame();
            if (TryFindCloseXButton(frame, out closeY))
            {
                Click1080(ModalCloseX, closeY, ClaimScreen.Missions, "Close Missions modal");
                SleepWithPauseCheck(1500);
            }

            return (dailyClaimed, weeklyTapped, seasonMissionsClaimed);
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

            var mainFrame = CaptureFrame();
            int spRedPx = CountNotificationRed(mainFrame, new Box1080(720, 68, 770, 106));
            if (spRedPx < RedBadgeMinPixels)
            {
                Log($"Season Pass: no red notification badge detected (redPx={spRedPx} < {RedBadgeMinPixels}); skipping without entering.");
                return 0;
            }

            Log($"Season Pass: red notification badge detected (redPx={spRedPx} >= {RedBadgeMinPixels}); entering Season Pass.");
            Click1080(MainSeasonPassX, MainSeasonPassY, ClaimScreen.MainMenu, "Open Season Pass");
            SleepWithPauseCheck(1800);

            var frame = CaptureFrame();
            if (!TryFindCloseXButton(frame, out int closeY))
            {
                Log("Season Pass modal not confirmed (Close X not detected); aborting Season Pass step safely.");
                return 0;
            }

            int claimed = 0;
            int scrollPages = 0;
            int scanIndex = 0;
            while (claimed < MaxSeasonPassClaims)
            {
                scanIndex++;
                WaitIfPaused();
                frame = CaptureFrame();
                if (!TryFindCloseXButton(frame, out _))
                {
                    Log("Season Pass modal closed unexpectedly; stopping Season Pass claim loop.");
                    break;
                }

                var candidate = FindBestSeasonPassFreeCell(frame);
                if (!candidate.Found)
                {
                    Log($"Season Pass scan #{scanIndex} (page {scrollPages}/{MaxSeasonPassScrollPages}): no unlocked highlighted free cell detected on right track (bestGlow={candidate.Glow:P1}, bestTop={candidate.TopGlow:P1}, bestBot={candidate.BottomGlow:P1}, lockWhitePx={candidate.LockWhitePx}).");

                    if (scrollPages >= MaxSeasonPassScrollPages)
                        break;

                    scrollPages++;
                    Scroll1080(
                        SeasonPassScrollX,
                        SeasonPassScrollY,
                        MouseWheelDeltaDown,
                        SeasonPassScrollNotchesPerPage,
                        ClaimScreen.SeasonPass,
                        $"Scroll Season Pass right track down (page {scrollPages}/{MaxSeasonPassScrollPages})");
                    SleepWithPauseCheck(700);
                    continue;
                }

                int clickY = Math.Clamp(candidate.CenterY, 195, 945);
                Log($"Season Pass scan #{scanIndex} (page {scrollPages}/{MaxSeasonPassScrollPages}): claiming free track reward #{claimed + 1} at (1240, {clickY}) [topY={candidate.TopY}, glow={candidate.Glow:P1}, topGlow={candidate.TopGlow:P1}, botGlow={candidate.BottomGlow:P1}, lockWhitePx={candidate.LockWhitePx}].");

                Click1080(1240, clickY, ClaimScreen.SeasonPass, $"Claim Season Pass free reward #{claimed + 1}");
                claimed++;
                SleepWithPauseCheck(2200);

                // Season Pass reward presentation overlay only responds to taps inside the portrait viewport (X: 555..1365);
                // (1160, 950) is safely inside viewport, strictly X >= 1080 (away from Get Premium), and above Close X.
                Click1080(SeasonPassDismissX, SeasonPassDismissY, ClaimScreen.SeasonPass, $"Dismiss Season Pass reward #{claimed}");
                SleepWithPauseCheck(1200);

                for (int dismissRetry = 1; dismissRetry <= 2; dismissRetry++)
                {
                    frame = CaptureFrame();
                    if (TryFindCloseXButton(frame, out _))
                        break;

                    Log($"Season Pass reward #{claimed}: Close X not yet visible after in-viewport dismiss; retrying ({dismissRetry}/2).");
                    Click1080(SeasonPassDismissX, SeasonPassDismissY, ClaimScreen.SeasonPass, $"Dismiss Season Pass reward #{claimed} retry {dismissRetry}");
                    SleepWithPauseCheck(1200);
                }
            }

            frame = CaptureFrame();
            if (TryFindCloseXButton(frame, out closeY))
            {
                Click1080(ModalCloseX, closeY, ClaimScreen.SeasonPass, "Close Season Pass modal");
                SleepWithPauseCheck(1500);
            }

            return claimed;
        }

        private (int BountiesClaimed, int BountiesGrabbed, int RewardsClaimed) ClaimAllianceBountiesAndRewards()
        {
            if (!_ocr.IsAvailable)
            {
                Log("Alliance: Windows OCR engine unavailable; skipping Alliance bounties/rewards safely.");
                return (0, 0, 0);
            }

            if (!EnsureOnMainMenu("before Alliance"))
            {
                Log("Alliance: not on main menu, skipping.");
                return (0, 0, 0);
            }

            Click1080(MainAllianceX, MainAllianceY, ClaimScreen.MainMenu, "Open Alliance tab");
            SleepWithPauseCheck(2200);

            var overviewFrame = CaptureFrame();
            if (!IsOnAllianceOverview(overviewFrame))
            {
                Log("Alliance: overview not confirmed on first click (checking once more after retry).");
                Click1080(MainAllianceX, MainAllianceY, ClaimScreen.MainMenu, "Open Alliance tab (retry)");
                SleepWithPauseCheck(2200);
                overviewFrame = CaptureFrame();
                if (!IsOnAllianceOverview(overviewFrame))
                {
                    Log("Alliance: overview still not confirmed (user may not be in an Alliance or loading timed out); skipping.");
                    Click1080(BottomMainX, BottomMainY, ClaimScreen.Alliance, "Return to Main Menu from Alliance");
                    SleepWithPauseCheck(1500);
                    return (0, 0, 0);
                }
            }

            int bountiesClaimed = 0;
            int bountiesGrabbed = 0;
            int rewardsClaimed = 0;

            // D1 & D2: Open Bounty Board ("See ALL >") to claim completed active bounties and grab bot-friendly ones
            if (_config.ClaimAllianceBounties)
            {
                try
                {
                    (bountiesClaimed, bountiesGrabbed) = ProcessAllianceBountyBoard();
                }
                catch (Exception ex)
                {
                    Log($"Alliance Bounty Board error: {ex.Message}");
                }
                finally
                {
                    CloseOpenAllianceModals("after Bounty Board");
                }
            }

            // D3 (2A): Check End of Week Rewards (PERSONAL & ALLIANCE)
            if (_config.ClaimAllianceRewards)
            {
                try
                {
                    rewardsClaimed = ClaimAllianceEndOfWeekRewards();
                }
                catch (Exception ex)
                {
                    Log($"Alliance End-of-Week Rewards error: {ex.Message}");
                }
                finally
                {
                    CloseOpenAllianceModals("after Alliance Rewards");
                }
            }

            Click1080(BottomMainX, BottomMainY, ClaimScreen.Alliance, "Return to Main Menu from Alliance");
            SleepWithPauseCheck(1500);

            return (bountiesClaimed, bountiesGrabbed, rewardsClaimed);
        }

        private (int Claimed, int Grabbed) ProcessAllianceBountyBoard()
        {
            Click1080(AllianceSeeAllX, AllianceSeeAllY, ClaimScreen.Alliance, "Open Alliance Bounty Board (See ALL)");
            SleepWithPauseCheck(2000);

            var frame = CaptureFrame();
            if (!TryFindCloseXButton(frame, out int closeY))
            {
                Log("Alliance Bounty Board modal not confirmed (Close X not detected); skipping Bounty Board.");
                return (0, 0);
            }

            int claimed = 0;
            int grabbed = 0;

            // D1. Claim all completed active bounties (up to 3)
            for (int iteration = 1; iteration <= MaxActiveBounties; iteration++)
            {
                WaitIfPaused();
                frame = CaptureFrame();
                if (!TryFindCloseXButton(frame, out closeY))
                {
                    Log("Alliance Bounty Board closed unexpectedly during active claim scan.");
                    break;
                }

                int completedSlotIndex = -1;
                string completedText = string.Empty;
                int curVal = 0, tgtVal = 0;

                for (int s = 0; s < ActiveBountySlots.Length; s++)
                {
                    string slotText = OcrBoxText(frame, ActiveBountySlots[s].Box);
                    if (TryParseCompletedProgress(slotText, out int c, out int t))
                    {
                        completedSlotIndex = s;
                        completedText = slotText;
                        curVal = c;
                        tgtVal = t;
                        break;
                    }
                }

                if (completedSlotIndex < 0)
                {
                    Log($"Alliance Active Bounties scan #{iteration}: no completed active bounty found.");
                    break;
                }

                var slot = ActiveBountySlots[completedSlotIndex];
                Log($"Alliance Active Bounty Slot #{completedSlotIndex + 1} COMPLETED ({curVal}/{tgtVal}: \"{completedText}\"); claiming at ({slot.ClickX}, {slot.ClickY}).");
                Click1080(slot.ClickX, slot.ClickY, ClaimScreen.AllianceBountyBoard, $"Claim Active Bounty Slot #{completedSlotIndex + 1}");
                SleepWithPauseCheck(1400);

                // Handle optional detail popup with centered CLAIM button at (960, 880)
                frame = CaptureFrame();
                string detailBtnText = OcrBoxText(frame, new Box1080(850, 835, 1070, 935));
                if (detailBtnText.Contains("CLAIM", StringComparison.OrdinalIgnoreCase) ||
                    detailBtnText.Contains("COLLECT", StringComparison.OrdinalIgnoreCase))
                {
                    Log($"Alliance Bounty detail popup detected (\"{detailBtnText}\"); clicking CLAIM at ({BountyDetailActionX}, {BountyDetailActionY}).");
                    Click1080(BountyDetailActionX, BountyDetailActionY, ClaimScreen.AllianceBountyBoard, "Confirm Claim Active Bounty");
                    SleepWithPauseCheck(1500);
                }
                else if (detailBtnText.Contains("DROP", StringComparison.OrdinalIgnoreCase) ||
                         detailBtnText.Contains("ABANDON", StringComparison.OrdinalIgnoreCase))
                {
                    Log($"Alliance Bounty detail popup unexpectedly showed \"{detailBtnText}\"; closing popup safely without dropping.");
                    if (TryFindCloseXButton(frame, out int popupCloseY))
                    {
                        Click1080(ModalCloseX, popupCloseY, ClaimScreen.AllianceBountyBoard, "Close unexpected detail popup");
                        SleepWithPauseCheck(1000);
                    }
                    break;
                }

                claimed++;
                DismissRewardPopup($"Dismiss Active Bounty #{iteration} popup");
                SleepWithPauseCheck(700);
            }

            // D2. Grab bot-friendly available bounties (1B strict filter) until active slots are full (3/3) or none eligible
            var failedBoardSlots = new HashSet<string>();

            for (int grabAttempt = 1; grabAttempt <= MaxActiveBounties; grabAttempt++)
            {
                WaitIfPaused();
                frame = CaptureFrame();
                if (!TryFindCloseXButton(frame, out closeY))
                {
                    Log("Alliance Bounty Board closed unexpectedly during grab scan.");
                    break;
                }

                int occupiedBefore = CountOccupiedActiveBounties(frame, out string activeSummary);
                Log($"Alliance Bounty grab scan #{grabAttempt}: active slots occupied={occupiedBefore}/{MaxActiveBounties} [{activeSummary}].");
                if (occupiedBefore >= MaxActiveBounties)
                    break;

                bool foundBest = false;
                int bestRow = -1;
                int bestCol = -1;
                BountyEvaluation bestEval = default;
                string bestText = string.Empty;

                for (int r = 0; r < AvailableBountyRows.Length; r++)
                {
                    var row = AvailableBountyRows[r];
                    for (int c = 0; c < AvailableBountyCols.Length; c++)
                    {
                        var col = AvailableBountyCols[c];
                        string key = $"R{r + 1}C{c + 1}";
                        var cardBox = new Box1080(col.Left, row.Top, col.Right, row.Bottom);
                        string ocrText = OcrBoxText(frame, cardBox);
                        var eval = EvaluateBountyCandidate(ocrText);

                        Log($"  Bounty {key}: text=\"{ocrText}\" => {(eval.Eligible ? $"ELIGIBLE(P{eval.Priority}, pts={eval.Points}, {eval.Reason})" : $"SKIP({eval.Reason})")}");

                        if (!eval.Eligible || failedBoardSlots.Contains(key))
                            continue;

                        if (!foundBest ||
                            eval.Priority > bestEval.Priority ||
                            (eval.Priority == bestEval.Priority && eval.Points > bestEval.Points))
                        {
                            foundBest = true;
                            bestRow = r;
                            bestCol = c;
                            bestEval = eval;
                            bestText = ocrText;
                        }
                    }
                }

                if (!foundBest)
                {
                    Log("Alliance Bounty Board: no bot-friendly bounty available under 1B filter; leaving remaining active slot(s) open.");
                    break;
                }

                var chosenCol = AvailableBountyCols[bestCol];
                var chosenRow = AvailableBountyRows[bestRow];
                string chosenKey = $"R{bestRow + 1}C{bestCol + 1}";

                Log($"Alliance Bounty Board: selecting {chosenKey} (\"{bestText}\", P{bestEval.Priority}, pts={bestEval.Points}, {bestEval.Reason}); clicking GRAB at ({chosenCol.CenterX}, {chosenRow.GrabBtnY}).");
                Click1080(chosenCol.CenterX, chosenRow.GrabBtnY, ClaimScreen.AllianceBountyBoard, $"Grab Bounty {chosenKey}");
                SleepWithPauseCheck(1200);

                // If clicking opened the detail modal (with centered GRAB button at 960, 880), click GRAB to confirm
                frame = CaptureFrame();
                string popupAction = OcrBoxText(frame, new Box1080(850, 835, 1070, 935));
                if (popupAction.Contains("GRAB", StringComparison.OrdinalIgnoreCase) ||
                    popupAction.Contains("6RAB", StringComparison.OrdinalIgnoreCase))
                {
                    Log($"Alliance Bounty detail popup opened (\"{popupAction}\"); confirming GRAB at ({BountyDetailActionX}, {BountyDetailActionY}).");
                    Click1080(BountyDetailActionX, BountyDetailActionY, ClaimScreen.AllianceBountyBoard, $"Confirm Grab Bounty {chosenKey}");
                    SleepWithPauseCheck(1200);

                    // If detail popup is still open (e.g. grab failed/disabled), close it back to Bounty Board
                    frame = CaptureFrame();
                    string stillPopup = OcrBoxText(frame, new Box1080(850, 835, 1070, 935));
                    if ((stillPopup.Contains("GRAB", StringComparison.OrdinalIgnoreCase) || stillPopup.Contains("6RAB", StringComparison.OrdinalIgnoreCase)) &&
                        TryFindCloseXButton(frame, out int detailCloseY))
                    {
                        Click1080(ModalCloseX, detailCloseY, ClaimScreen.AllianceBountyBoard, $"Close Bounty detail popup {chosenKey}");
                        SleepWithPauseCheck(1000);
                    }
                }

                DismissRewardPopup($"Dismiss Bounty grab {chosenKey} toast");
                SleepWithPauseCheck(700);

                frame = CaptureFrame();
                int occupiedAfter = CountOccupiedActiveBounties(frame, out _);
                if (occupiedAfter > occupiedBefore)
                {
                    grabbed++;
                    Log($"Alliance Bounty {chosenKey} grabbed successfully (occupied {occupiedBefore} -> {occupiedAfter}).");
                }
                else
                {
                    failedBoardSlots.Add(chosenKey);
                    Log($"Alliance Bounty {chosenKey} did not increase occupied count ({occupiedBefore} -> {occupiedAfter}); marking slot skipped for this cycle.");
                }
            }

            // Close Bounty Board
            frame = CaptureFrame();
            if (TryFindCloseXButton(frame, out closeY))
            {
                Click1080(ModalCloseX, closeY, ClaimScreen.AllianceBountyBoard, "Close Alliance Bounty Board");
                SleepWithPauseCheck(1500);
            }

            return (claimed, grabbed);
        }

        private int ClaimAllianceEndOfWeekRewards()
        {
            int totalClaimed = 0;

            totalClaimed += TryClaimSingleAllianceRewardPanel("PERSONAL", AlliancePersonalRewardsX, AlliancePersonalRewardsY);
            totalClaimed += TryClaimSingleAllianceRewardPanel("ALLIANCE", AllianceGroupRewardsX, AllianceGroupRewardsY);

            return totalClaimed;
        }

        private int TryClaimSingleAllianceRewardPanel(string label, int cardX, int cardY)
        {
            WaitIfPaused();
            var overview = CaptureFrame();
            if (!IsOnAllianceOverview(overview))
            {
                Log($"Alliance Rewards ({label}): not on Alliance overview, skipping.");
                return 0;
            }

            Click1080(cardX, cardY, ClaimScreen.Alliance, $"Open Alliance End-of-Week Rewards ({label})");
            SleepWithPauseCheck(1600);

            var frame = CaptureFrame();
            if (!TryFindCloseXButton(frame, out int closeY))
            {
                Log($"Alliance Rewards ({label}): modal not confirmed (no Close X), skipping.");
                return 0;
            }

            int claimed = 0;
            for (int iteration = 1; iteration <= MaxAllianceRewardClaimsPerModal; iteration++)
            {
                WaitIfPaused();
                frame = CaptureFrame();
                if (!TryFindCloseXButton(frame, out closeY))
                    break;

                var words = _ocr.RecognizeCropWords(
                    frame.Bgra,
                    frame.Width,
                    frame.Height,
                    frame.Stride,
                    frame.ToPixelRect(new Box1080(620, 160, 1300, 935)),
                    upscaleFactor: 2);

                OcrWordHit? claimHit = null;
                foreach (var hit in words)
                {
                    if (hit.Text.Equals("CLAIMED", StringComparison.OrdinalIgnoreCase) ||
                        hit.LineText.Contains("CLAIMED", StringComparison.OrdinalIgnoreCase))
                        continue;

                    bool isClaimWord =
                        string.Equals(hit.Text, "CLAIM", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(hit.Text, "COLLECT", StringComparison.OrdinalIgnoreCase) ||
                        hit.Text.StartsWith("CLAIM", StringComparison.OrdinalIgnoreCase);

                    if (!isClaimWord)
                        continue;

                    // Strict anti-purchase guard on OCR line text
                    if (hit.LineText.Contains("GOLD", StringComparison.OrdinalIgnoreCase) ||
                        hit.LineText.Contains("BUY", StringComparison.OrdinalIgnoreCase) ||
                        hit.LineText.Contains("$", StringComparison.OrdinalIgnoreCase) ||
                        hit.LineText.Contains("PREMIUM", StringComparison.OrdinalIgnoreCase) ||
                        hit.LineText.Contains("BUNDLE", StringComparison.OrdinalIgnoreCase))
                        continue;

                    int refX = frame.ToRefX(hit.CenterX);
                    int refY = frame.ToRefY(hit.CenterY);
                    if (refX >= 640 && refX <= 1280 && refY >= 180 && refY <= 920)
                    {
                        claimHit = hit;
                        break;
                    }
                }

                if (claimHit == null)
                {
                    Log($"Alliance Rewards ({label}) scan #{iteration}: no CLAIM button detected.");
                    break;
                }

                int clickX = frame.ToRefX(claimHit.Value.CenterX);
                int clickY = frame.ToRefY(claimHit.Value.CenterY);
                Log($"Alliance Rewards ({label}) scan #{iteration}: clicking OCR \"{claimHit.Value.Text}\" (line=\"{claimHit.Value.LineText}\") at ({clickX}, {clickY}).");
                Click1080(clickX, clickY, ClaimScreen.AllianceRewards, $"Claim Alliance {label} Reward #{iteration}");
                claimed++;
                SleepWithPauseCheck(1500);

                DismissRewardPopup($"Dismiss Alliance {label} Reward #{iteration}");
                SleepWithPauseCheck(500);
            }

            frame = CaptureFrame();
            if (TryFindCloseXButton(frame, out closeY))
            {
                Click1080(ModalCloseX, closeY, ClaimScreen.AllianceRewards, $"Close Alliance {label} Rewards modal");
                SleepWithPauseCheck(1200);
            }

            return claimed;
        }

        private void CloseOpenAllianceModals(string stage)
        {
            for (int i = 0; i < 2; i++)
            {
                try
                {
                    var frame = CaptureFrame();
                    if (!TryFindCloseXButton(frame, out int closeY))
                        return;

                    Log($"Closing lingering Alliance modal ({stage}, attempt {i + 1}/2) at (960, {closeY}).");
                    Click1080(ModalCloseX, closeY, ClaimScreen.AllianceBountyBoard, $"Close Alliance modal ({stage})");
                    SleepWithPauseCheck(1200);
                }
                catch (Exception ex)
                {
                    Log($"CloseOpenAllianceModals warning ({stage}): {ex.Message}");
                    return;
                }
            }
        }

        private bool IsOnAllianceOverview(RgbFrame frame)
        {
            if (TryFindCloseXButton(frame, out _))
                return false;

            string headerText = OcrBoxText(frame, new Box1080(700, 215, 1220, 310));
            string rewardsText = OcrBoxText(frame, new Box1080(700, 645, 1220, 750));
            bool ok =
                headerText.Contains("BOUNT", StringComparison.OrdinalIgnoreCase) ||
                headerText.Contains("ACTIVE", StringComparison.OrdinalIgnoreCase) ||
                rewardsText.Contains("PERSONAL", StringComparison.OrdinalIgnoreCase) ||
                rewardsText.Contains("ALLIANCE", StringComparison.OrdinalIgnoreCase);

            Log($"Alliance overview check: ok={ok}, header=\"{headerText}\", rewards=\"{rewardsText}\".");
            return ok;
        }

        private int CountOccupiedActiveBounties(RgbFrame frame, out string summary)
        {
            int occupied = 0;
            var parts = new List<string>(ActiveBountySlots.Length);

            for (int i = 0; i < ActiveBountySlots.Length; i++)
            {
                string text = OcrBoxText(frame, ActiveBountySlots[i].Box);
                bool hasSlotContent =
                    ProgressFractionRegex.IsMatch(text) ||
                    text.Contains("POINTS", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("CARD", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("WIN", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("PLAY", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("MOVE", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("DESTROY", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("DISCARD", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("ACTIVATE", StringComparison.OrdinalIgnoreCase);

                if (hasSlotContent)
                    occupied++;

                parts.Add($"S{i + 1}:{(hasSlotContent ? text : "EMPTY")}");
            }

            summary = string.Join(" ; ", parts);
            return occupied;
        }

        private static bool TryParseCompletedProgress(string ocrText, out int current, out int target)
        {
            current = 0;
            target = 0;
            if (string.IsNullOrWhiteSpace(ocrText))
                return false;

            var matches = ProgressFractionRegex.Matches(ocrText);
            for (int i = matches.Count - 1; i >= 0; i--)
            {
                if (int.TryParse(matches[i].Groups[1].Value, out int c) &&
                    int.TryParse(matches[i].Groups[2].Value, out int t) &&
                    t > 0 && t <= 500 && c >= t)
                {
                    current = c;
                    target = t;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 1B strict bounty filter tailored for Conquest Turn 1-3 auto-farming bots.
        /// Explicitly blocks mechanic/card-specific and 4/5/6-Cost bounties; only grabs bot-friendly tasks.
        /// </summary>
        private static BountyEvaluation EvaluateBountyCandidate(string rawOcrText)
        {
            if (string.IsNullOrWhiteSpace(rawOcrText))
                return new BountyEvaluation(false, -1, 0, "empty OCR");

            string normalized = Regex.Replace(rawOcrText.ToLowerInvariant(), @"[^a-z0-9\-\+\s]", " ");
            normalized = Regex.Replace(normalized, @"\s+", " ").Trim();
            string compact = normalized.Replace(" ", "");

            int points = 0;
            var ptsMatch = PointsRegex.Match(rawOcrText);
            if (ptsMatch.Success)
                int.TryParse(ptsMatch.Groups[1].Value, out points);

            // 1. Hard blocklist: mechanics, deck-specific cards, and high-cost/late-game requirements
            (string Token, string Label)[] blockedTokens =
            {
                ("destroy", "destroy"),
                ("discard", "discard"),
                ("move", "move"),
                ("activate", "activate"),
                ("skill", "skills"),
                ("winwith", "win-with specific card"),
                ("winujth", "win-with specific card"),
                ("winw1th", "win-with specific card"),
                ("4cost", "4-cost (turn limit 3)"),
                ("5cost", "5-cost (turn limit 3)"),
                ("6cost", "6-cost (turn limit 3)"),
                ("20ormore", "20+ power"),
                ("20power", "20+ power"),
                ("all3", "win all 3 locations"),
                ("3locations", "win all 3 locations"),
                ("8cube", "8 cubes"),
                ("4cube", "4+ cubes"),
                ("retreat", "opponent retreat"),
                ("merge", "merge"),
                ("afflict", "afflict"),
                ("banish", "banish"),
                ("endofturn", "end-of-turn"),
                ("create", "create cards"),
                ("buff", "buff cards")
            };

            string compactNoDash = compact.Replace("-", "");
            foreach (var (token, label) in blockedTokens)
            {
                if (compactNoDash.Contains(token, StringComparison.Ordinal))
                    return new BountyEvaluation(false, -1, points, $"blocked:{label}");
            }

            // 2. Tier 1 (Priority 100): guaranteed fast progress during Turn 1-3 auto-play
            if (compactNoDash.Contains("1cost") || compactNoDash.Contains("2cost") || compactNoDash.Contains("3cost"))
                return new BountyEvaluation(true, 100, points, "tier1:1-3 cost cards");

            if (normalized.Contains("play cards") || compactNoDash.Contains("playcards"))
                return new BountyEvaluation(true, 100, points, "tier1:play cards");

            if (normalized.Contains("draw") && normalized.Contains("card"))
                return new BountyEvaluation(true, 100, points, "tier1:draw cards");

            if (normalized.Contains("spend") && normalized.Contains("energy"))
                return new BountyEvaluation(true, 100, points, "tier1:spend energy");

            // 3. Tier 2 (Priority 60): doable during Conquest auto-farming
            if (compactNoDash.Contains("10orless") || normalized.Contains("less power"))
                return new BountyEvaluation(true, 60, points, "tier2:win location <=10 power");

            if (normalized.Contains("fill") || compactNoDash.Contains("4cards"))
                return new BountyEvaluation(true, 60, points, "tier2:fill/4 cards location");

            if (compactNoDash.Contains("1card"))
                return new BountyEvaluation(true, 60, points, "tier2:win location 1 card");

            if (normalized.Contains("win a location") || normalized.Contains("win locations"))
                return new BountyEvaluation(true, 60, points, "tier2:win location");

            if (normalized.Contains("on reveal") || normalized.Contains("ongoing"))
                return new BountyEvaluation(true, 60, points, "tier2:on-reveal/ongoing");

            if (normalized.Contains("snap"))
                return new BountyEvaluation(true, 60, points, "tier2:snap");

            if (normalized.Contains("win") && (normalized.Contains("match") || normalized.Contains("game")))
                return new BountyEvaluation(true, 60, points, "tier2:win matches");

            // Fail-closed for 1B: skip unknown/unrecognized bounties rather than grabbing deck-specific ones
            return new BountyEvaluation(false, -1, points, "unrecognized-fail-closed");
        }

        private string OcrBoxText(RgbFrame frame, Box1080 box)
        {
            return _ocr.RecognizeCropText(frame.Bgra, frame.Width, frame.Height, frame.Stride, frame.ToPixelRect(box), upscaleFactor: 2);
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

        private (bool Found, int TopY, int CenterY, double TopGlow, double BottomGlow) FindBestClaimableSeasonMission(RgbFrame frame)
        {
            bool found = false;
            int bestTopY = 0;
            double bestScore = -1.0;
            double bestTopGlow = 0.0;
            double bestBotGlow = 0.0;

            double maxObservedTop = 0.0;
            double maxObservedBot = 0.0;

            // Scan Season/Chapter tab content area (X: 760..1160, Y: 180..950) for bright pink-lavender or cyan glowing claimable cards
            for (int y = 180; y <= 845; y += 4)
            {
                var topStats = frame.CountMatchingPixels(new Box1080(760, y, 1160, y + 14), IsSeasonMissionGlow);
                var botStats = frame.CountMatchingPixels(new Box1080(760, y + 76, 1160, y + 102), IsSeasonMissionGlow);

                if (topStats.Ratio > maxObservedTop) maxObservedTop = topStats.Ratio;
                if (botStats.Ratio > maxObservedBot) maxObservedBot = botStats.Ratio;

                if (topStats.Ratio >= SeasonMissionTopGlowMin && botStats.Ratio >= SeasonMissionBottomGlowMin)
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

            return (true, bestTopY, bestTopY + 46, bestTopGlow, bestBotGlow);
        }

        private int ClaimInboxRewards()
        {
            if (!EnsureOnMainMenu("before Inbox"))
            {
                Log("Inbox: not on main menu, skipping.");
                return 0;
            }

            var mainFrame = CaptureFrame();
            int badgeRedPx = CountNotificationRed(mainFrame, new Box1080(1145, 22, 1205, 65));
            if (badgeRedPx < InboxBadgeMinPixels)
            {
                Log($"Inbox: no red notification badge detected (redPx={badgeRedPx} < {InboxBadgeMinPixels}); skipping without entering.");
                return 0;
            }

            Log($"Inbox: red notification badge detected (redPx={badgeRedPx} >= {InboxBadgeMinPixels}); opening News/Inbox at ({MainInboxX}, {MainInboxY}).");
            if (!OpenInboxListModal())
                return 0;

            int claimed = 0;
            int lastDotY = -100;
            int sameDotAttempts = 0;

            for (int iteration = 1; iteration <= MaxInboxMailClaims; iteration++)
            {
                WaitIfPaused();
                var frame = CaptureFrame();
                if (!TryFindCloseXButton(frame, out _))
                {
                    Log($"Inbox scan #{iteration}: modal not open, checking if unread mail remains.");
                    if (!IsOnMainMenu())
                        break;

                    var recheck = CaptureFrame();
                    int remBadge = CountNotificationRed(recheck, new Box1080(1145, 22, 1205, 65));
                    if (remBadge < InboxBadgeMinPixels || !OpenInboxListModal())
                        break;

                    frame = CaptureFrame();
                }

                // Ensure we are on the INBOX list tab (not stuck on NEWS/COMMUNITY)
                if (!IsOnInboxListScreen(frame))
                {
                    Click1080(InboxTabX, InboxTabY, ClaimScreen.Inbox, "Switch to INBOX tab");
                    SleepWithPauseCheck(1200);
                    frame = CaptureFrame();
                }

                if (!TryFindUnreadInboxMailDot(frame, out int dotY, out int dotRedPx))
                {
                    Log($"Inbox scan #{iteration}: no unread mail red dot remaining.");
                    break;
                }

                if (Math.Abs(dotY - lastDotY) <= 18)
                {
                    sameDotAttempts++;
                    if (sameDotAttempts >= 2)
                    {
                        Log($"Inbox scan #{iteration}: unread dot at Y={dotY} did not clear after retry; stopping safely to avoid loop.");
                        break;
                    }
                }
                else
                {
                    lastDotY = dotY;
                    sameDotAttempts = 0;
                }

                int cardClickY = Math.Clamp(dotY + 38, 175, 910);
                Log($"Inbox scan #{iteration}: found unread mail dot at Y={dotY} (redPx={dotRedPx}); opening mail at (960, {cardClickY}).");
                Click1080(RefCenterX, cardClickY, ClaimScreen.Inbox, $"Open unread Inbox mail #{iteration}");
                SleepWithPauseCheck(1800);

                frame = CaptureFrame();
                bool claimedThisMail = TryClickInboxDetailClaimButton(frame, iteration);
                if (claimedThisMail)
                {
                    claimed++;
                    SleepWithPauseCheck(2000);
                    DismissRewardPopup($"Dismiss Inbox mail #{iteration} reward");
                    SleepWithPauseCheck(800);
                }

                // Return to Inbox list if still on mail detail view
                frame = CaptureFrame();
                if (!IsOnInboxListScreen(frame) && !IsOnMainMenu())
                {
                    DismissRewardPopup($"Dismiss Inbox detail overlay #{iteration}");
                    SleepWithPauseCheck(500);
                    frame = CaptureFrame();
                    if (!IsOnInboxListScreen(frame) && TryFindCloseXButton(frame, out int detailCloseY))
                    {
                        Click1080(ModalCloseX, detailCloseY, ClaimScreen.Inbox, $"Close Inbox mail detail #{iteration}");
                        SleepWithPauseCheck(1300);
                    }
                }
            }

            var endFrame = CaptureFrame();
            if (TryFindCloseXButton(endFrame, out int closeY))
            {
                Click1080(ModalCloseX, closeY, ClaimScreen.Inbox, "Close Inbox modal");
                SleepWithPauseCheck(1500);
            }

            return claimed;
        }

        private bool OpenInboxListModal()
        {
            Click1080(MainInboxX, MainInboxY, ClaimScreen.MainMenu, "Open News/Inbox");
            SleepWithPauseCheck(2200);

            var frame = CaptureFrame();
            if (!TryFindCloseXButton(frame, out _))
            {
                Log("Inbox modal not confirmed on first click; retrying top-right icon once.");
                Click1080(MainInboxX, MainInboxY, ClaimScreen.MainMenu, "Open News/Inbox (retry)");
                SleepWithPauseCheck(2200);
                frame = CaptureFrame();
                if (!TryFindCloseXButton(frame, out _))
                {
                    Log("Inbox modal still not confirmed (Close X not detected); aborting Inbox step safely.");
                    return false;
                }
            }

            Click1080(InboxTabX, InboxTabY, ClaimScreen.Inbox, "Select INBOX tab");
            SleepWithPauseCheck(1200);
            return true;
        }

        private bool IsOnInboxListScreen(RgbFrame frame)
        {
            if (!_ocr.IsAvailable)
                return TryFindCloseXButton(frame, out _);

            string topTabs = OcrBoxText(frame, new Box1080(580, 55, 1320, 130));
            return topTabs.Contains("INBOX", StringComparison.OrdinalIgnoreCase) ||
                   topTabs.Contains("NEWS", StringComparison.OrdinalIgnoreCase) ||
                   topTabs.Contains("COMMUNITY", StringComparison.OrdinalIgnoreCase);
        }

        private static bool TryFindUnreadInboxMailDot(RgbFrame frame, out int dotCenterY, out int redPx)
        {
            dotCenterY = 0;
            redPx = 0;

            // Unread mail red dots sit along the right edge of each mail card (X: 1168..1205, Y: 145..920)
            for (int y = 145; y <= 885; y += 8)
            {
                int count = CountNotificationRed(frame, new Box1080(1168, y, 1205, y + 34));
                if (count >= RedBadgeMinPixels)
                {
                    // Refine vertical center inside the detected band
                    int bestY = y;
                    int bestCount = count;
                    for (int dy = 2; dy <= 16; dy += 2)
                    {
                        int c2 = CountNotificationRed(frame, new Box1080(1168, y + dy, 1205, y + dy + 34));
                        if (c2 > bestCount)
                        {
                            bestCount = c2;
                            bestY = y + dy;
                        }
                    }

                    dotCenterY = bestY + 17;
                    redPx = bestCount;
                    return true;
                }
            }

            return false;
        }

        private bool TryClickInboxDetailClaimButton(RgbFrame frame, int iteration)
        {
            if (!_ocr.IsAvailable)
            {
                Log($"Inbox mail #{iteration}: Windows OCR unavailable; cannot safely locate CLAIM button.");
                return false;
            }

            var words = _ocr.RecognizeCropWords(
                frame.Bgra,
                frame.Width,
                frame.Height,
                frame.Stride,
                frame.ToPixelRect(new Box1080(620, 150, 1300, 960)),
                upscaleFactor: 2);

            OcrWordHit? bestHit = null;
            int bestRefY = -1;

            foreach (var hit in words)
            {
                if (hit.Text.Equals("CLAIMED", StringComparison.OrdinalIgnoreCase) ||
                    hit.LineText.Contains("CLAIMED", StringComparison.OrdinalIgnoreCase))
                    continue;

                bool isClaimWord =
                    string.Equals(hit.Text, "CLAIM", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(hit.Text, "COLLECT", StringComparison.OrdinalIgnoreCase) ||
                    hit.Text.StartsWith("CLAIM", StringComparison.OrdinalIgnoreCase);

                if (!isClaimWord)
                    continue;

                // Exclude titles like "Claim your Drops!" and any purchase/external link text
                if (hit.LineText.Contains("DROPS", StringComparison.OrdinalIgnoreCase) ||
                    hit.LineText.Contains("YOUR", StringComparison.OrdinalIgnoreCase) ||
                    hit.LineText.Contains("HTTP", StringComparison.OrdinalIgnoreCase) ||
                    hit.LineText.Contains("GOLD", StringComparison.OrdinalIgnoreCase) ||
                    hit.LineText.Contains("BUY", StringComparison.OrdinalIgnoreCase) ||
                    hit.LineText.Contains("$", StringComparison.OrdinalIgnoreCase) ||
                    hit.LineText.Contains("SHOP", StringComparison.OrdinalIgnoreCase) ||
                    hit.LineText.Contains("STORE", StringComparison.OrdinalIgnoreCase) ||
                    hit.LineText.Contains("BUNDLE", StringComparison.OrdinalIgnoreCase) ||
                    hit.LineText.Contains("PREMIUM", StringComparison.OrdinalIgnoreCase))
                    continue;

                int refX = frame.ToRefX(hit.CenterX);
                int refY = frame.ToRefY(hit.CenterY);
                if (refX < 640 || refX > 1280 || refY < 420 || refY > 945)
                    continue;

                // Prefer the lowest matching CLAIM button inside the mail detail panel
                if (refY > bestRefY)
                {
                    bestRefY = refY;
                    bestHit = hit;
                }
            }

            if (bestHit == null)
            {
                Log($"Inbox mail #{iteration}: no CLAIM button detected in detail view.");
                return false;
            }

            int clickX = frame.ToRefX(bestHit.Value.CenterX);
            int clickY = frame.ToRefY(bestHit.Value.CenterY);
            Log($"Inbox mail #{iteration}: clicking OCR \"{bestHit.Value.Text}\" (line=\"{bestHit.Value.LineText}\") at ({clickX}, {clickY}).");
            Click1080(clickX, clickY, ClaimScreen.Inbox, $"Claim Inbox mail #{iteration}");
            return true;
        }

        private (bool Found, int TopY, int CenterY, double Glow, double TopGlow, double BottomGlow, int LockWhitePx) FindBestSeasonPassFreeCell(RgbFrame frame)
        {
            bool found = false;
            int bestTopY = 0;
            double bestScore = -1.0;
            double bestGlow = 0.0;
            double bestTopGlow = 0.0;
            double bestBotGlow = 0.0;
            int bestLockWhite = 0;

            double maxGlow = 0.0;
            double maxTop = 0.0;
            double maxBot = 0.0;
            int maxGlowLockWhite = 0;

            // Scan ONLY right reward cell interior (X: 1185..1355, excluding tier hexagon at X: 1120..1180); strictly avoid left paid panel (X < 1080).
            // Y extends to 850 (cell 850..970) so bottom-edge claimable tiers (e.g. Tier 29 at Y=840..965) are cleanly detected.
            for (int y = 180; y <= 850; y += 10)
            {
                var glowStats = frame.CountMatchingPixels(new Box1080(1185, y, 1355, y + 120), IsSeasonPassGlow);
                var topStats = frame.CountMatchingPixels(new Box1080(1185, y, 1355, y + 22), IsSeasonPassGlow);
                var botStats = frame.CountMatchingPixels(new Box1080(1185, y + 98, 1355, y + 120), IsSeasonPassGlow);
                // White padlock sits at X: 1180..1210, Y: y+55..y+105 (~146-150 white px on locked tiers vs 0 px on unlocked FREE tiers).
                var lockStats = frame.CountMatchingPixels(new Box1080(1180, y + 55, 1210, y + 105), IsPureWhite);

                if (glowStats.Ratio > maxGlow)
                {
                    maxGlow = glowStats.Ratio;
                    maxTop = topStats.Ratio;
                    maxBot = botStats.Ratio;
                    maxGlowLockWhite = lockStats.Matches;
                }

                if (glowStats.Ratio >= SeasonPassGlowMin &&
                    topStats.Ratio >= SeasonPassTopGlowMin &&
                    botStats.Ratio >= SeasonPassBottomGlowMin &&
                    lockStats.Matches < SeasonPassPadlockWhiteMax)
                {
                    double score = glowStats.Ratio + topStats.Ratio + botStats.Ratio;
                    if (score > bestScore)
                    {
                        found = true;
                        bestScore = score;
                        bestTopY = y;
                        bestGlow = glowStats.Ratio;
                        bestTopGlow = topStats.Ratio;
                        bestBotGlow = botStats.Ratio;
                        bestLockWhite = lockStats.Matches;
                    }
                }
            }

            if (!found)
                return (false, 0, 0, maxGlow, maxTop, maxBot, maxGlowLockWhite);

            return (true, bestTopY, bestTopY + 60, bestGlow, bestTopGlow, bestBotGlow, bestLockWhite);
        }

        private (bool Confirmed, double AnchorCyan, double CardCyan) VerifyShopCreditsSection(RgbFrame frame)
        {
            var anchorStats = frame.CountMatchingPixels(new Box1080(835, 125, 882, 170), IsShopCreditsCyan);
            var cardStats = frame.CountMatchingPixels(new Box1080(740, 360, 860, 485), IsShopCreditsCyan);
            bool confirmed = anchorStats.Ratio >= ShopCreditsAnchorCyanMin && cardStats.Ratio >= ShopCreditsCardCyanMin;
            return (confirmed, anchorStats.Ratio, cardStats.Ratio);
        }

        private bool TryFindCloseXButton(RgbFrame frame, out int closeCenterY1080)
        {
            closeCenterY1080 = ModalCloseY;
            var box = new Box1080(926, 976, 994, 1054);
            var redStats = frame.CountMatchingPixels(box, IsCloseXRed);
            var whiteStats = frame.CountMatchingPixels(box, IsPureWhite);
            if (redStats.Ratio < CloseXRedRatioMin || whiteStats.Ratio < CloseXWhiteRatioMin)
                return false;

            int x1 = frame.MapX(box.Left);
            int x2 = frame.MapX(box.Right);
            int y1 = frame.MapY(box.Top);
            int y2 = frame.MapY(box.Bottom);
            int minY = int.MaxValue;
            int maxY = -1;

            for (int y = y1; y < y2; y++)
            {
                int rowOffset = y * frame.Stride;
                for (int x = x1; x < x2; x++)
                {
                    int idx = rowOffset + (x * 4);
                    if (IsCloseXRed(frame.Bgra[idx + 2], frame.Bgra[idx + 1], frame.Bgra[idx]))
                    {
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }

            if (maxY >= minY)
                closeCenterY1080 = Math.Clamp(frame.ToRefY((minY + maxY) / 2), 995, 1035);

            return true;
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
                    if (TryFindCloseXButton(frame, out int closeY))
                    {
                        Click1080(ModalCloseX, closeY, ClaimScreen.Missions, "Recovery close modal X");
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

        private void Scroll1080(int x1080, int y1080, int wheelDelta, int steps, ClaimScreen screen, string reason)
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

            sx = Math.Clamp(sx, _config.Window.Left + 5, _config.Window.Right - 5);
            sy = Math.Clamp(sy, _config.Window.Top + 5, _config.Window.Bottom - 5);

            Log($"Scroll [{screen}] {reason}: ref=({x1080},{y1080}) -> screen=({sx},{sy}), delta={wheelDelta}x{steps}");
            SystemUtilities.ScrollWheel(sx, sy, wheelDelta, steps);
        }

        private static void AssertSafeClickTarget(int x1080, int y1080, ClaimScreen screen, string reason)
        {
            bool inCloseX = x1080 >= 925 && x1080 <= 995 && y1080 >= 975 && y1080 <= 1055;
            bool inMainNav = x1080 >= 910 && x1080 <= 1010 && y1080 >= 985 && y1080 <= 1055;

            switch (screen)
            {
                case ClaimScreen.Missions:
                    // Strictly forbid Refill Missions 120 Gold button (X: 1030..1190, Y: 330..388, with safety margin)
                    if (x1080 >= 1015 && x1080 <= 1210 && y1080 >= 310 && y1080 <= 410)
                        throw new InvalidOperationException($"Blocked unsafe Missions click inside 120 Gold Refill zone: ({x1080},{y1080}) [{reason}]");

                    bool inMissionTabs = x1080 >= 720 && x1080 <= 1200 && y1080 >= 70 && y1080 <= 115;
                    bool inWeeklyBand = y1080 >= 220 && y1080 <= 290;
                    bool inDailyBand = y1080 >= 445 && y1080 <= 930;
                    if (!inMissionTabs && !inWeeklyBand && !inDailyBand && !inCloseX)
                        throw new InvalidOperationException($"Blocked out-of-bounds Missions click: ({x1080},{y1080}) [{reason}]");
                    break;

                case ClaimScreen.SeasonMissions:
                    bool inSeasonTabs = x1080 >= 720 && x1080 <= 1200 && y1080 >= 70 && y1080 <= 115;
                    bool inSeasonCardBand = x1080 >= 730 && x1080 <= 1190 && y1080 >= 180 && y1080 <= 950;
                    if (!inSeasonTabs && !inSeasonCardBand && !inCloseX)
                        throw new InvalidOperationException($"Blocked out-of-bounds Season Missions click: ({x1080},{y1080}) [{reason}]");
                    break;

                case ClaimScreen.Shop:
                    // Strictly allow only: Credits shortcut anchor, 25 Free Credits button (X: 750..850, Y: 495..540), or bottom MAIN tab.
                    bool inCreditsAnchor = x1080 >= 835 && x1080 <= 885 && y1080 >= 125 && y1080 <= 170;
                    bool inFreeCreditsBtn = x1080 >= 750 && x1080 <= 850 && y1080 >= 495 && y1080 <= 540;
                    if (!inCreditsAnchor && !inFreeCreditsBtn && !inMainNav)
                        throw new InvalidOperationException($"Blocked unsafe Shop click outside whitelisted zones: ({x1080},{y1080}) [{reason}]");
                    break;

                case ClaimScreen.SeasonPass:
                    // Strictly forbid left panel (X < 1080, contains $9.99 Get Premium!)
                    bool inRightTrack = x1080 >= 1100 && x1080 <= 1360 && y1080 >= 180 && y1080 <= 950;
                    if (!inRightTrack && !inCloseX)
                        throw new InvalidOperationException($"Blocked unsafe Season Pass click outside right track/close X: ({x1080},{y1080}) [{reason}]");
                    break;

                case ClaimScreen.Alliance:
                    bool inSeeAll = x1080 >= 1080 && x1080 <= 1220 && y1080 >= 245 && y1080 <= 305;
                    bool inRewardsCards = x1080 >= 710 && x1080 <= 1210 && y1080 >= 650 && y1080 <= 810;
                    if (!inSeeAll && !inRewardsCards && !inMainNav && !inCloseX)
                        throw new InvalidOperationException($"Blocked unsafe Alliance click outside whitelisted zones: ({x1080},{y1080}) [{reason}]");
                    break;

                case ClaimScreen.AllianceBountyBoard:
                    bool inBountyArea = x1080 >= 720 && x1080 <= 1205 && y1080 >= 130 && y1080 <= 935;
                    if (!inBountyArea && !inCloseX)
                        throw new InvalidOperationException($"Blocked unsafe Alliance Bounty Board click: ({x1080},{y1080}) [{reason}]");
                    break;

                case ClaimScreen.AllianceRewards:
                    bool inRewardsModal = x1080 >= 640 && x1080 <= 1280 && y1080 >= 180 && y1080 <= 920;
                    if (!inRewardsModal && !inCloseX)
                        throw new InvalidOperationException($"Blocked unsafe Alliance Rewards click: ({x1080},{y1080}) [{reason}]");
                    break;

                case ClaimScreen.Inbox:
                    bool inInboxTab = x1080 >= 580 && x1080 <= 820 && y1080 >= 60 && y1080 <= 130;
                    bool inInboxContent = x1080 >= 640 && x1080 <= 1280 && y1080 >= 150 && y1080 <= 950;
                    if (!inInboxTab && !inInboxContent && !inCloseX)
                        throw new InvalidOperationException($"Blocked unsafe Inbox click: ({x1080},{y1080}) [{reason}]");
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

        private static bool IsSeasonMissionBrightPink(byte r, byte g, byte b)
            => b >= 185 && r >= 150 && (b - g) >= 40 && (r - g) >= 25;

        private static bool IsSeasonMissionGlow(byte r, byte g, byte b)
            => IsSeasonMissionBrightPink(r, g, b) || IsMissionBrightCyan(r, g, b);

        private static bool IsWeeklyBarCyan(byte r, byte g, byte b)
            => b >= 180 && g >= 150 && (b - r) >= 60;

        private static bool IsShopCreditsCyan(byte r, byte g, byte b)
            => b >= 180 && g >= 150 && (b - r) >= 40;

        private static bool IsShopCooldownRed(byte r, byte g, byte b)
            => r >= 150 && (r - g) >= 70 && (r - b) >= 50;

        private static bool IsSeasonPassCyanGlow(byte r, byte g, byte b)
            => b >= 190 && g >= 145 && (b - r) >= 60;

        private static bool IsSeasonPassPurpleGlow(byte r, byte g, byte b)
            => b >= 155 && r >= 95 && (b - g) >= 40 && (r - g) >= 15;

        private static bool IsSeasonPassGlow(byte r, byte g, byte b)
            => IsSeasonPassPurpleGlow(r, g, b) || IsSeasonPassCyanGlow(r, g, b);
    }
}
