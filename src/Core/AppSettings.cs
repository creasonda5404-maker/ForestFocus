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

        [DataMember] public string Theme;          // the dashboard's style: one of Looks.Styles (Forest is the original look)
        [DataMember] public string Accent;         // "" = the style's own accent, or one of Looks.Accents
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

        // Music
        [DataMember] public bool EdgeGlow;            // light around the screen in the album's colours while music plays
        [DataMember] public int EdgeGlowStrength;     // 1 soft, 2 normal, 3 bright
        [DataMember] public bool DesktopLyrics;       // the line being sung, in a small capsule above the taskbar
        [DataMember] public bool LyricsOnline;        // look lyrics up on lrclib.net (sends title + artist)
        [DataMember] public bool SproutDances;        // the small island's leaf sways while something plays
        [DataMember] public bool PillVolumeWheel;     // mouse wheel on the small island = PC volume
        [DataMember] public bool LiquidMotion;        // the island pours open and folds like a drop (off = the spring it always had)
        [DataMember] public bool SpotifyAutoStart;    // start Spotify's light player together with Forest Focus (once set up)
        [DataMember] public string SpotifyDeviceName; // the name shown in Spotify's device list
        [DataMember] public int SpotifyVolume;        // the light player's own volume, 0-100
        [DataMember] public System.Collections.Generic.List<MusicPin> Pins; // pinned playlists / albums

        // Claude
        [DataMember] public string DuetUrl;           // the page the Duet tab reopens (claude.ai only)

        // Tools
        [DataMember] public bool ClipboardHistory;    // remember recent copied text (in memory only)
        [DataMember] public string ToolsView;         // one of ToolViewIds
        [DataMember] public string MusicView;         // Lyrics (Queue and Spotify were removed; the calendar has its own tab)

        // Calendar (more calendar fields go right below this block)
        [DataMember] public System.Collections.Generic.List<CalendarFeed> Calendars; // connected calendars; each address is kept protected

        // Wireless battery (more battery fields go right below this block)
        [DataMember] public bool BatteryWatch;        // read the battery of wireless devices (headset, mouse, controller)
        [DataMember] public int BatteryLowPercent;    // "low" from this level down
        [DataMember] public bool BatteryLowNotice;    // a small card on the island when a device gets low

        // Automations (more automation fields go right below this block)
        [DataMember] public System.Collections.Generic.List<Rule> Rules; // "when X, do Y"

        // Time: timer, stopwatch and reminders (this part's fields go right below this line)
        [DataMember] public bool TimerSound;         // a soft chime when the free timer is up or a reminder is due
        [DataMember] public bool TimerSoundRepeat;   // the timer's chime comes a few more times until it is answered
        [DataMember] public bool TimerOnPill;        // the small island shows a running free timer as a ring around the leaf

        // Sound: player volume, output device, microphone (this part's fields go right below this line)
        [DataMember] public bool MicDot;              // a small dot on the small island while a program uses the microphone (off by default)

        // Clip: clipboard and notes upgrade (this part's fields go right below this line)
        [DataMember] public bool ClickPastes;          // a click on a copied text pastes it (else it only copies)

        // Pc: brightness, disks and top programs (this part's fields go right below this line)
        [DataMember] public bool PcBrightness;        // brightness sliders in Tools > PC (off = no monitor is ever talked to)
        [DataMember] public bool GameDesktop;         // tabbed out of a game that leaves a black screen (Forza Horizon): clear it, show the desktop

        // Game: crosshair (Game tab)
        [DataMember] public string GameView;           // the Game tab's view: Crosshair (first) or Resolution
        [DataMember] public bool CrosshairOn;          // a crosshair in the middle of the screen (off by default)
        [DataMember] public string CrosshairWhen;      // Fortnite | Fullscreen | Always
        [DataMember] public string CrosshairStyle;     // Crosshair.Styles
        [DataMember] public string CrosshairColor;     // Invert or a colour name (Crosshair.Colors)
        [DataMember] public int CrosshairLength, CrosshairThickness, CrosshairGap, CrosshairDot, CrosshairOutline, CrosshairOpacity;

        public CrosshairSpec CrosshairSpec()
        {
            var s = new CrosshairSpec { Style = CrosshairStyle, Color = CrosshairColor, Length = CrosshairLength, Thickness = CrosshairThickness,
                                        Gap = CrosshairGap, Dot = CrosshairDot, Outline = CrosshairOutline, Opacity = CrosshairOpacity };
            Crosshair.Clamp(s);
            return s;
        }

        // Keys: hotkeys and commands for the running app (this part's fields go right below this line)
        [DataMember] public string[] Shortcuts;      // five keyboard shortcuts ("Ctrl+Alt+F"), "" = not set (ShortcutPlan slots)

        // Pill: the small island's music looks (this part's fields go right below this line)
        [DataMember] public string PillMusicLook;       // the small island while music plays: Sprout (as before), Cover, CoverTitle

        // Downloads: download and Steam cards (this part's fields go right below this line)
        [DataMember] public bool DownloadCards;      // a card when a file has finished arriving in the Downloads folder
        [DataMember] public bool SteamCards;         // a card when Steam has finished downloading a game or an update

        // Comforts: pin, time line, hide from capture, restart (this part's fields go right below this line)

        // Grab: screenshots, colour picker, text from the screen
        [DataMember] public bool GrabCopyAtOnce;      // every new screenshot goes to the clipboard at once (off by default)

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
            EdgeGlow = true; EdgeGlowStrength = 2; DesktopLyrics = true; LyricsOnline = true; SproutDances = true; PillVolumeWheel = true;
            SpotifyAutoStart = false; SpotifyDeviceName = "Forest Focus"; SpotifyVolume = 70;
            Pins = new System.Collections.Generic.List<MusicPin>();
            DuetUrl = DefaultDuetUrl; ClipboardHistory = true; ToolsView = "PC"; MusicView = "Lyrics";
            // look defaults
            Accent = "";
            // calendar defaults
            Calendars = new System.Collections.Generic.List<CalendarFeed>();
            // battery defaults
            BatteryWatch = true; BatteryLowPercent = 15; BatteryLowNotice = true;
            // automation defaults
            Rules = new System.Collections.Generic.List<Rule>();
            // Time defaults (right below this line)
            TimerSound = true;
            TimerSoundRepeat = true;
            TimerOnPill = true;

            // Sound defaults (right below this line)
            MicDot = false;

            // Clip defaults (right below this line)
            ClickPastes = true;

            // Pc defaults (right below this line)
            PcBrightness = true;
            GameDesktop = true;
            GameView = "Crosshair";
            CrosshairOn = false; CrosshairWhen = Crosshair.WhenFortnite; CrosshairStyle = Crosshair.Cross; CrosshairColor = Crosshair.Invert;
            CrosshairLength = 6; CrosshairThickness = 2; CrosshairGap = 3; CrosshairDot = 2; CrosshairOutline = 0; CrosshairOpacity = 100;

            // Keys defaults (right below this line)
            Shortcuts = ShortcutPlan.Clean(null);   // none is set at the start

            // Pill defaults (right below this line)
            PillMusicLook = PillMusic.Sprout;

            // Downloads defaults (right below this line)
            DownloadCards = true;
            SteamCards = true;

            // Comforts defaults (right below this line)

            // Grab defaults
            GrabCopyAtOnce = false;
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
            if (!Looks.IsStyle(Theme)) Theme = "Forest";
            if (!Looks.IsAccent(Accent)) Accent = "";
            if (ReducedMotion != "System" && ReducedMotion != "On" && ReducedMotion != "Off") ReducedMotion = "System";
            if (PillDisplay != "Countdown" && PillDisplay != "Study" && PillDisplay != "Both") PillDisplay = "Countdown";
            AutoCollapseSeconds = Clamp(AutoCollapseSeconds, 4, 120);
            IdlePauseMinutes = Clamp(IdlePauseMinutes, 0, 60);
            DailyGoalMinutes = Clamp(DailyGoalMinutes, 0, 16 * 60);
            EdgeGlowStrength = Clamp(EdgeGlowStrength, 1, 3);
            SpotifyVolume = Clamp(SpotifyVolume, 0, 100);
            if (Pins == null) Pins = new System.Collections.Generic.List<MusicPin>();
            Pins.RemoveAll(p => p == null || string.IsNullOrEmpty(p.Uri));
            if (Pins.Count > 24) Pins.RemoveRange(24, Pins.Count - 24);
            SpotifyDeviceName = CleanDeviceName(SpotifyDeviceName);
            if (!IsClaudeUrl(DuetUrl)) DuetUrl = DefaultDuetUrl;
            if (Array.IndexOf(ToolViewIds, ToolsView) < 0) ToolsView = "PC"; // "Calendar" too: it is a tab of its own now
            MusicView = "Lyrics"; // the only Music view left (Queue, Spotify and the Calendar chip were removed)
            SpotifyAutoStart = false; // the Spotify player was removed (2026-12-05): it is never started
            // calendar checks
            if (Calendars == null) Calendars = new System.Collections.Generic.List<CalendarFeed>();
            Calendars.RemoveAll(c => c == null || string.IsNullOrEmpty(c.Secret));
            if (Calendars.Count > 8) Calendars.RemoveRange(8, Calendars.Count - 8);
            // battery checks
            BatteryLowPercent = Clamp(BatteryLowPercent, 5, 50);
            // automation checks
            if (Rules == null) Rules = new System.Collections.Generic.List<Rule>();
            Rules.RemoveAll(r => r == null);
            if (Rules.Count > 40) Rules.RemoveRange(40, Rules.Count - 40);
            // Time checks (right below this line)

            // Sound checks (right below this line)

            // Clip checks (right below this line)

            // Pc checks (right below this line)
            if (GameView != "Resolution") GameView = "Crosshair";
            CrosshairSpec ch = CrosshairSpec();
            CrosshairWhen = Crosshair.CleanWhen(CrosshairWhen); CrosshairStyle = ch.Style; CrosshairColor = ch.Color;
            CrosshairLength = ch.Length; CrosshairThickness = ch.Thickness; CrosshairGap = ch.Gap; CrosshairDot = ch.Dot; CrosshairOutline = ch.Outline; CrosshairOpacity = ch.Opacity;

            // Keys checks (right below this line)
            Shortcuts = ShortcutPlan.Clean(Shortcuts);

            // Pill checks (right below this line)
            PillMusicLook = PillMusic.Clean(PillMusicLook);

            // Downloads checks (right below this line)

            // Comforts checks (right below this line)
        }

        public const string DefaultDuetUrl = "https://claude.ai/";

        /// <summary>The views of the Tools tab, in the order they are shown.</summary>
        public static readonly string[] ToolViewIds = { "PC", "Mixer", "Clipboard", "Notes", "Automations" };

        /// <summary>Only Claude's own site may be remembered as the Duet tab's page.</summary>
        public static bool IsClaudeUrl(string url)
        {
            Uri u;
            if (string.IsNullOrEmpty(url) || url.Length > 2000 || !Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
            if (u.Scheme != Uri.UriSchemeHttps) return false;
            string h = u.Host.ToLowerInvariant();
            return h == "claude.ai" || h.EndsWith(".claude.ai", StringComparison.Ordinal);
        }

        /// <summary>
        /// The address the Duet tab reopens on: a page of the Claude app itself, without its query, and never a
        /// sign-in / sign-out step (reopening one of those would sign you out or replay a one-time link). Null = keep
        /// what is remembered now.
        /// </summary>
        public static string DuetPageToRemember(string url)
        {
            if (!IsClaudeUrl(url)) return null;
            var u = new Uri(url);
            if (u.Host.ToLowerInvariant() != "claude.ai") return null; // help, status and other side sites are not the app
            string path = u.AbsolutePath;
            if (path.Length > 300) return null;
            string low = path.ToLowerInvariant();
            foreach (string step in new[] { "login", "logout", "signup", "oauth", "auth", "magic", "verify", "sso", "callback", "onboarding", "invite" })
                if (low.Contains(step)) return null;
            return "https://claude.ai" + path;
        }

        /// <summary>The device name goes on a command line: letters, digits, spaces and a few safe marks only.</summary>
        public static string CleanDeviceName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "Forest Focus";
            var sb = new System.Text.StringBuilder();
            foreach (char c in name)
                if (char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '_' || c == '.') sb.Append(c);
            string s = sb.ToString().Trim();
            if (s.Length > 40) s = s.Substring(0, 40).Trim();
            return s.Length == 0 ? "Forest Focus" : s;
        }

        /// <summary>Restore every preference to its default but keep window placement and the startup choice.</summary>
        public AppSettings DefaultsKeepingPlacement()
        {
            var d = new AppSettings();
            d.AnchorX = AnchorX;
            d.AnchorY = AnchorY;
            d.Displays = Displays;
            d.LaunchAtStartup = LaunchAtStartup;
            d.Pins = Pins;                         // your pinned music and pages are content, not preferences
            d.SpotifyDeviceName = SpotifyDeviceName;
            d.DuetUrl = DuetUrl;
            d.Calendars = Calendars;               // connected calendars and your automations are content too
            d.Rules = Rules;
            return d;
        }

        private static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }
    }

    /// <summary>A playlist, album or song pinned in the Music tab.</summary>
    [DataContract]
    public sealed class MusicPin
    {
        [DataMember] public string Uri;      // spotify:playlist:...
        [DataMember] public string Title;
        [DataMember] public string CoverUrl; // optional
    }
}

