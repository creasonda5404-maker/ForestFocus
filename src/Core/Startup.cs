using System;

namespace ForestFocus.Core
{
    /// <summary>Does Windows start the app at sign-in? Decided from the two registry values Windows itself uses.</summary>
    public static class StartupEntry
    {
        /// <summary>The name of the value under ...\CurrentVersion\Run (and of its mark under StartupApproved\Run).</summary>
        public const string Name = "ForestFocus";

        /// <summary>
        /// <paramref name="runValue"/> = the value under Run (null when there is none); <paramref name="approved"/> =
        /// the value of the same name under Explorer\StartupApproved\Run (null when there is none), where the startup
        /// list of Task Manager and Settings keeps "disabled" as an odd first byte.
        /// </summary>
        public static bool IsOn(string runValue, byte[] approved)
        {
            if (runValue == null || runValue.Trim().Length == 0) return false;
            return approved == null || approved.Length == 0 || (approved[0] & 1) == 0;
        }

        /// <summary>The command Windows runs at sign-in for this program file.</summary>
        public static string Command(string exePath) { return "\"" + exePath + "\" --startup"; }
    }
}
