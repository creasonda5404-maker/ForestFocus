using System;
using System.Globalization;
using System.IO;

namespace ForestFocus.Core
{
    /// <summary>
    /// The hands of the automations: one method per thing a rule can do. Each returns null for "done" or a short
    /// sentence that says why not. There are two sets of hands: the real ones (in the app) and the dry ones below,
    /// which only write down what they were asked to do.
    /// </summary>
    public interface IRuleActions
    {
        /// <summary>Said before each action: the rule it belongs to, as its first sentence.</summary>
        void About(string rule);

        string MusicPause();
        string MusicPlay();
        string MusicNext();
        string VolumeSet(int percent);
        string VolumeMute(bool mute);
        string AppMute(string key, string name, bool mute);
        string FocusStart();
        string FocusPause();
        string FocusEnd();
        string TimerStart(int minutes, string label);
        string Message(IslandNote note);
        string Open(string target);
        string Light(bool on);
        string Lyrics(bool on);
        string Style(string name);
        string BrightnessSet(int percent);
    }

    /// <summary>
    /// Test runs: nothing is done. Every action becomes one line in a log file ("2026-12-04 15:30:02 dry MusicPause
    /// (rule "When a game opens")") and counts as done. The one exception is a message: its card is harmless (it is
    /// drawn on the test's own window), so it is handed on to be shown, and logged like the rest.
    /// </summary>
    public sealed class DryRuleActions : IRuleActions
    {
        private readonly string _path;
        private readonly Func<DateTime> _localNow;
        private readonly Action<IslandNote> _show;
        private string _rule = "";

        public DryRuleActions(string logPath, Func<DateTime> localNow, Action<IslandNote> show)
        {
            _path = logPath;
            _localNow = localNow;
            _show = show;
        }

        private string Log(string what)
        {
            try
            {
                File.AppendAllText(_path, _localNow().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " dry " + what + " (rule \"" + _rule + "\")" + Environment.NewLine);
            }
            catch (Exception) { }
            return null;
        }

        public void About(string rule) { _rule = rule ?? ""; }

        public string MusicPause() { return Log("MusicPause"); }
        public string MusicPlay() { return Log("MusicPlay"); }
        public string MusicNext() { return Log("MusicNext"); }
        public string VolumeSet(int percent) { return Log("VolumeSet " + percent.ToString(CultureInfo.InvariantCulture)); }
        public string VolumeMute(bool mute) { return Log(mute ? "VolumeMute" : "VolumeUnmute"); }
        public string AppMute(string key, string name, bool mute) { return Log((mute ? "AppMute " : "AppUnmute ") + name); }
        public string FocusStart() { return Log("FocusStart"); }
        public string FocusPause() { return Log("FocusPause"); }
        public string FocusEnd() { return Log("FocusEnd"); }
        public string TimerStart(int minutes, string label) { return Log(("TimerStart " + minutes.ToString(CultureInfo.InvariantCulture) + " " + label).Trim()); }
        public string Open(string target) { return Log("Open " + target); }
        public string Light(bool on) { return Log(on ? "LightOn" : "LightOff"); }
        public string Lyrics(bool on) { return Log(on ? "LyricsOn" : "LyricsOff"); }
        public string Style(string name) { return Log("Style " + name); }
        public string BrightnessSet(int percent) { return Log("BrightnessSet " + percent.ToString(CultureInfo.InvariantCulture)); }

        public string Message(IslandNote note)
        {
            Log("Message \"" + (note == null ? "" : note.Title) + "\"");
            if (note != null && _show != null) _show(note);
            return null;
        }
    }

    /// <summary>Hands one rule's action to a set of hands: the only place that knows which stored name means which method.</summary>
    public static class RuleRunner
    {
        /// <param name="note">The card of a message action (the caller builds it: it knows the icons and the event).</param>
        /// <param name="exists">Is there a file or folder with this path, right now.</param>
        /// <returns>Null = done; otherwise why not.</returns>
        public static string Run(IRuleActions hands, ActionKind kind, string arg, IslandNote note, Func<string, bool> exists)
        {
            arg = arg ?? "";
            switch (kind)
            {
                case ActionKind.MusicPause: return hands.MusicPause();
                case ActionKind.MusicPlay: return hands.MusicPlay();
                case ActionKind.MusicNext: return hands.MusicNext();
                case ActionKind.VolumeSet:
                    int percent;
                    return RuleCheck.TryPercent(arg, out percent) ? hands.VolumeSet(percent) : RuleText.NotComplete;
                case ActionKind.VolumeMute: return hands.VolumeMute(true);
                case ActionKind.VolumeUnmute: return hands.VolumeMute(false);
                case ActionKind.AppMute:
                case ActionKind.AppUnmute:
                    string key, name;
                    RuleCheck.SplitApp(arg, out key, out name);
                    return key.Length == 0 ? RuleText.NotComplete : hands.AppMute(key, name, kind == ActionKind.AppMute);
                case ActionKind.FocusStart: return hands.FocusStart();
                case ActionKind.FocusPause: return hands.FocusPause();
                case ActionKind.FocusEnd: return hands.FocusEnd();
                case ActionKind.TimerStart:
                    int timerMinutes;
                    string timerLabel;
                    return TimeWords.TryRule(arg, out timerMinutes, out timerLabel) ? hands.TimerStart(timerMinutes, timerLabel) : RuleText.NotComplete;
                case ActionKind.Message:
                    return note == null || string.IsNullOrEmpty(note.Title) ? RuleText.NotComplete : hands.Message(note);
                case ActionKind.Open:
                    string target = OpenTarget.Clean(arg);
                    OpenProblem problem = OpenTarget.Check(target, exists);
                    if (problem == OpenProblem.NotFound) return RuleText.FileNotFound;
                    return problem == OpenProblem.None ? hands.Open(target) : RuleText.CouldNotOpen;
                case ActionKind.LightOn: return hands.Light(true);
                case ActionKind.LightOff: return hands.Light(false);
                case ActionKind.LyricsOn: return hands.Lyrics(true);
                case ActionKind.LyricsOff: return hands.Lyrics(false);
                case ActionKind.Style:
                    return Looks.IsStyle(arg) ? hands.Style(arg) : RuleText.OtherVersion;
                case ActionKind.BrightnessSet:
                    int brightness;
                    return RuleCheck.TryPercent(arg, out brightness) ? hands.BrightnessSet(brightness) : RuleText.NotComplete;
            }
            return RuleText.OtherVersion;
        }
    }
}
