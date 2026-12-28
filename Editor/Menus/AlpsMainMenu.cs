using UnityEditor;
using UnityEngine;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// The ALPS menu in the editor's menu bar: the ALPS Timeline window first, where shows are
    /// made, then the tools that bring older work over (VRSL fixtures, old shows), About, and a
    /// Debug submenu for the tools that rebuild the demo and the test fixtures, which only the
    /// projects that develop ALPS compile. A gap of more than ten in priority draws a separator.
    /// </summary>
    public static class AlpsMainMenu
    {
        public const string Root = "ALPS/";

        public const string DebugRoot = Root + "Debug/";

        public const string RepositoryUrl = "https://github.com/adzukyat/ALPS";

        public const int TimelinePriority = 0;

        /// <summary>Migrate VRSL Fixtures and Convert Shows to ALPS Timeline, one after the other.</summary>
        public const int MigrationPriority = 20;

        private const int AboutPriority = 40;

        public const int DebugPriority = 100;

        [MenuItem(Root + "About ALPS", false, AboutPriority)]
        private static void About()
        {
            Application.OpenURL(RepositoryUrl);
        }
    }
}
