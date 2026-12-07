using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>Download and Steam cards: the part's rows in Settings (the cards themselves are the island's note cards).</summary>
    internal sealed partial class IslandWindow
    {
        /// <summary>DOWNLOADS: one switch for each kind of card.</summary>
        private void AddDownloadsSettings(StackPanel sp)
        {
            AppSettings st = _c.Settings;
            Section(sp, "DOWNLOADS");
            sp.Children.Add(Row("Card when a download is finished", "The file's name, with a button to show it",
                DownloadsSwitch("Card when a download is finished", st.DownloadCards, v => st.DownloadCards = v)));
            sp.Children.Add(Row("Card when Steam finishes a game", "A game or an update is ready to play",
                DownloadsSwitch("Card when Steam finishes a game", st.SteamCards, v => st.SteamCards = v)));
            if (_c.Downloads != null) _c.Downloads.Apply(); // the page is built again after "Restore defaults": the watchers follow
        }

        private UIElement DownloadsSwitch(string name, bool value, Action<bool> set)
        {
            UIElement sw = Switch(value, v => { set(v); if (_c.Downloads != null) _c.Downloads.Apply(); });
            AutomationProperties.SetName(sw, name);
            return sw;
        }
    }
}
