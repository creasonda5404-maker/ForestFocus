using System;
using System.Runtime.Serialization;

namespace ForestFocus.Core
{
    [DataContract]
    public sealed class AppSettings
    {
        [DataMember] public int WorkMinutes;
        [DataMember] public int BreakSeconds;

        [DataMember] public bool SoundEnabled;        // master mute is the inverse
        [DataMember] public double Volume;              // 0..1
        [DataMember] public string SoundTheme;
        [DataMember] public bool MilestoneSounds;      // 60-minute melody
        [DataMember] public bool SessionSounds;        // start / end sounds
        [DataMember] public bool Encouragement;        // occasional kind messages

        [DataMember] public string Theme;          // Forest | Meadow
        [DataMember] public string ReducedMotion;  // System | On | Off
        [DataMember] public bool Glass;                // subtle transparency

        [DataMember] public bool AutoCollapse;
        [DataMember] public int AutoCollapseSeconds;
        [DataMember] public string PillDisplay; // legacy (the compact island no longer shows text)
        [DataMember] public bool ProgressHint;  // faint progress ring around the leaf (off by default)
        [DataMember] public bool EdgePeek;      // collapsed island tucks into a sliver at the top edge until hovered (off by default)

        [DataMember] public bool ResumeAfterLock;      // after sleep/lock/unlock
        [DataMember] public bool StartSessionOnLaunch;
        [DataMember] public int IdlePauseMinutes;         // 0 = off (opt-in)
        [DataMember] public bool QuietInFullscreen;    // hide + defer reminders during fullscreen apps / presentations
        [DataMember] public int DailyGoalMinutes;         // 0 = no goal

        [DataMember] public bool LaunchAtStartup;

        // Window placement (physical pixels of the pill's top-centre point). NaN = not placed yet.
        [DataMember] public double AnchorX;
        [DataMember] public double AnchorY;

        // Per-display placement and expansion, keyed by a stable display identifier.
        [DataMember] public System.Collections.Generic.Dictionary<string, DisplayPlacement> Displays;

        public AppSettings() { SetDefaults(); }

        // DataContract deserialization skips constructors/initializers, so defaults are applied here
        // (fields missing from an older settings file keep their defaults).
        [OnDeserializing]
        private void OnDeserializing(StreamingContext c) { SetDefaults(); }

        private void SetDefaults()
        {
            WorkMinutes = 20; BreakSeconds = 20;
            SoundEnabled = true; Volume = 0.6; SoundTheme = "ForestChimes";
            MilestoneSounds = true; SessionSounds = true; Encouragement = true;
            Theme = "Forest"; ReducedMotion = "System"; Glass = false;
            AutoCollapse = true; AutoCollapseSeconds = 12; PillDisplay = "Countdown"; ProgressHint = false; EdgePeek = false;
            ResumeAfterLock = true; StartSessionOnLaunch = false; IdlePauseMinutes = 0;
            QuietInFullscreen = true; DailyGoalMinutes = 0; LaunchAtStartup = false;
            AnchorX = double.NaN; AnchorY = double.NaN;
            Displays = new System.Collections.Generic.Dictionary<string, DisplayPlacement>();
        }

        public void Normalize()
        {
            if (Displays == null) Displays = new System.Collections.Generic.Dictionary<string, DisplayPlacement>();
            WorkMinutes = Clamp(WorkMinutes, 1, 120);
            BreakSeconds = Clamp(BreakSeconds, 5, 300);
            if (double.IsNaN(Volume) || Volume < 0) Volume = 0;
            if (Volume > 1) Volume = 1;
            if (SoundTheme != "ForestChimes" && SoundTheme != "SoftMarimba" && SoundTheme != "MorningGarden") SoundTheme = "ForestChimes";
            if (Theme != "Forest" && Theme != "Meadow") Theme = "Forest";
            if (ReducedMotion != "System" && ReducedMotion != "On" && ReducedMotion != "Off") ReducedMotion = "System";
            if (PillDisplay != "Countdown" && PillDisplay != "Study" && PillDisplay != "Both") PillDisplay = "Countdown";
            AutoCollapseSeconds = Clamp(AutoCollapseSeconds, 4, 120);
            IdlePauseMinutes = Clamp(IdlePauseMinutes, 0, 60);
            DailyGoalMinutes = Clamp(DailyGoalMinutes, 0, 16 * 60);
        }

        /// <summary>Restore every preference to its default but keep window placement and the startup choice.</summary>
        public AppSettings DefaultsKeepingPlacement()
        {
            var d = new AppSettings();
            d.AnchorX = AnchorX;
            d.AnchorY = AnchorY;
            d.Displays = Displays;
            d.LaunchAtStartup = LaunchAtStartup;
            return d;
        }

        private static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }
    }
}

