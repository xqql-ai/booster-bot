using BoosterBot.Models;
using BoosterBot.Resources;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace BoosterBot
{
    internal class BaseBot : IBoosterBot
    {
        protected readonly string _logPath;
        protected readonly BotConfig _config;
        protected readonly GameUtilities _game;
        protected readonly int _retreatAfterTurn;
        protected Random _rand { get; set; }
        protected Stopwatch _matchTimer { get; set; }

        public BaseBot(BotConfig config, int retreat)
        {
            _config = config;
            _logPath = config.LogPath;
            _retreatAfterTurn = retreat;
            _game = new GameUtilities(_config);
            _rand = new Random();

            // If the bot is running on a lower resolution, we need to adjust the confidence level to account for slight variations in image quality
            if (_config.Downscaled)
                _game.SetDefaultConfidence(0.9);

            PrintShortcutInfo();
        }

        public virtual void Run() { }

        public string GetLogPath() => _logPath;

        protected void PrintShortcutInfo()
        {
            Console.WriteLine(Strings.Log_Info_Shortcuts);
            Console.WriteLine("   " + Strings.Log_Info_Shortcuts_Pause);
            Console.WriteLine("   " + Strings.Log_Info_Shortcuts_Quit);
            Console.WriteLine();
        }

        protected void Log(List<string> keys, bool verboseOnly = false)
        {
            foreach (var key in keys)
                Log(key, verboseOnly);

            CheckForPause();
        }

        protected void Log(string key, bool verboseOnly = false, List<FindReplaceValue> replace = null)
        {
            if (!verboseOnly || _config.Verbose)
                Logger.Log(_config.Localizer, key, _logPath, replace: replace);

            CheckForPause();
        }

        protected void LogCountdown(int seconds, string preface = "Continuing in", bool verboseOnly = false)
        {
            for (int i = seconds; i > 0; i--)
            {
                Console.WriteLine($"{preface} {i} second{(i == 1 ? "" : "s")}...", _logPath);
                Thread.Sleep(1000);
            }
        }

        protected bool Check(Func<IdentificationResult> funcCheck)
        {
            var result = funcCheck();
            Log(result.Logs, true);
            return result.IsMatch;
        }

        protected void CheckForPause()
        {
            var paused = HotkeyManager.IsPaused;
            if (paused)
                Logger.Log(_config.Localizer, "Log_BotPaused", _logPath);

            while (HotkeyManager.IsPaused)
                Thread.Sleep(100);

            if (paused)
                Logger.Log(_config.Localizer, "Log_BotResuming", _logPath);
        }

        protected void SleepWithPauseCheck(int totalMs)
        {
            const int stepMs = 250;
            int remaining = totalMs;
            while (remaining > 0)
            {
                CheckForPause();
                int chunk = Math.Min(stepMs, remaining);
                Thread.Sleep(chunk);
                remaining -= chunk;
            }
        }

        protected int PerformEscalatedRecovery(int recoveryCycle)
        {
            int nextCycle = recoveryCycle + 1;
            int backoffSeconds = nextCycle switch
            {
                1 => 15,
                2 => 30,
                _ => 60
            };

            Logger.Log(_config.Localizer,
                $"[AntiStuck] Unable to identify game state after 5 blind resets (recovery cycle #{nextCycle}). Running escalated recovery sequence (Ctrl+Alt+P to pause, Ctrl+Alt+Q or Ctrl+C to exit).",
                _logPath,
                directWrite: true);

            CheckForPause();
            _config.GetWindowPositions();

            // 0. Never interrupt active matchmaking during escalated recovery
            if (_game.CanIdentifyMatchmakingScreen(out var mmDetails))
            {
                Logger.Log(_config.Localizer,
                    $"[AntiStuck] Matchmaking screen detected during escalated recovery ({mmDetails}); skipping dismiss clicks so matchmaking can complete.",
                    _logPath,
                    directWrite: true);
                return recoveryCycle;
            }

            // 1. Safely dismiss Confirm Your Deck modal via Not Ready if detected
            if (_game.TryDismissConfirmDeckModal())
            {
                SleepWithPauseCheck(500);
                _config.GetWindowPositions();
                if (!_game.CanIdentifyConfirmDeckModal())
                {
                    Logger.Log(_config.Localizer,
                        "[AntiStuck] Confirm Your Deck modal dismissed during escalated recovery; resuming state detection immediately.",
                        _logPath,
                        directWrite: true);
                    return nextCycle;
                }
            }

            // 2. Click bottom-center modal close X if present
            bool clickedCloseX = _game.TryClickModalCloseX();
            if (clickedCloseX)
                SleepWithPauseCheck(1200);

            // 3. Detect & dismiss centered full-screen announcement/event popup (e.g. 03:00 daily reset XP Sprint "LET'S GO!")
            if (!clickedCloseX && _game.TryClickCenteredAnnouncementButton())
            {
                SleepWithPauseCheck(1500);
                _game.ClickLeftBlackEdgeDismiss();
                SleepWithPauseCheck(800);
                _game.ClickMainMenuNav();
                SleepWithPauseCheck(1500);
                _config.GetWindowPositions();
                if (!_game.CanIdentifyCenteredAnnouncementModal())
                {
                    Logger.Log(_config.Localizer,
                        $"[AntiStuck] Centered announcement popup dismissed during escalated recovery cycle #{nextCycle}; resuming state detection immediately.",
                        _logPath,
                        directWrite: true);
                    return nextCycle;
                }
            }

            // 4. Click left black edge to dismiss full-screen overlays/popups
            _game.ClickLeftBlackEdgeDismiss();
            SleepWithPauseCheck(800);

            // 5. Send ESC as a gentle modal dismiss
            _game.PressEscKey();
            SleepWithPauseCheck(800);

            // 6. Click bottom-center MAIN nav tab to return to main menu
            _game.ClickMainMenuNav();
            SleepWithPauseCheck(1500);

            Logger.Log(_config.Localizer,
                $"[AntiStuck] Escalated recovery cycle #{nextCycle} finished. Backing off {backoffSeconds}s before retrying state detection...",
                _logPath,
                directWrite: true);
            SleepWithPauseCheck(backoffSeconds * 1000);

            return nextCycle;
        }
    }
}
