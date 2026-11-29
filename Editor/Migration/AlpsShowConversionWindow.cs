using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// Lists the directors of the open scenes whose Timeline still holds ALPS Lighting Tracks,
    /// converts each into an ALPS Show track (<see cref="AlpsShowConverter"/>) and shows the
    /// report: before converting what the conversion would change, after it what it changed,
    /// clip by clip.
    /// </summary>
    public sealed class AlpsShowConversionWindow : EditorWindow
    {
        private sealed class Row
        {
            public PlayableDirector Director;
            public AlpsShowConversionResult Report;
            /// <summary>The report is of a conversion this window made, not of one it would make.</summary>
            public bool Applied;
        }

        private List<Row> _rows = new List<Row>();
        private readonly Dictionary<int, AlpsShowConversionResult> _applied = new Dictionary<int, AlpsShowConversionResult>();
        private readonly HashSet<int> _open = new HashSet<int>();
        private Vector2 _scroll;

        [MenuItem(AlpsMainMenu.Root + "Convert Shows to ALPS Timeline", false, AlpsMainMenu.MigrationPriority + 1)]
        public static void Open()
        {
            var window = GetWindow<AlpsShowConversionWindow>(true);
            window.titleContent = new GUIContent(AlpsStrings.Tr("convert.title"));
            window.minSize = new Vector2(480f, 360f);
            window.Refresh();
        }

        private void OnEnable()
        {
            Refresh();
        }

        private void OnFocus()
        {
            Refresh();
        }

        /// <summary>
        /// Every edit of the hierarchy lands here while the window is open, so only the list of
        /// directors follows it: converting a large show for its report takes long enough to slow
        /// such edits down, and the reports are made again when the window takes the focus.
        /// </summary>
        private void OnHierarchyChange()
        {
            Refresh(false);
            Repaint();
        }

        private void Refresh()
        {
            Refresh(true);
        }

        private void Refresh(bool convert)
        {
            var previous = new Dictionary<int, Row>();
            foreach (var row in _rows)
            {
                if (row.Director != null)
                {
                    previous[row.Director.GetInstanceID()] = row;
                }
            }

            _rows = new List<Row>();
            foreach (var director in AlpsShowConverter.FindDirectors())
            {
                var id = director.GetInstanceID();
                var applied = _applied.TryGetValue(id, out var report);
                if (!applied)
                {
                    report = !convert && previous.TryGetValue(id, out var known) && !known.Applied && known.Director.playableAsset == director.playableAsset
                        ? known.Report
                        : AlpsShowConverter.Preview(director);
                }

                _rows.Add(new Row
                {
                    Director = director,
                    Report = report,
                    Applied = applied,
                });
            }
        }

        private void OnGUI()
        {
            EditorGUILayout.HelpBox(AlpsStrings.Tr("convert.help"), MessageType.Info);
            if (_rows.Count == 0)
            {
                GUILayout.Label(AlpsStrings.Tr("convert.none"), EditorStyles.centeredGreyMiniLabel);
                return;
            }

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            foreach (var row in _rows)
            {
                if (row.Director == null)
                {
                    continue;
                }

                DrawRow(row);
                EditorGUILayout.Space();
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawRow(Row row)
        {
            var director = row.Director;
            var report = row.Report;
            var hasShow = AlpsShowConverter.HasShow(director);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(true))
                    {
                        EditorGUILayout.ObjectField(director, typeof(PlayableDirector), true);
                        EditorGUILayout.ObjectField(director.playableAsset, typeof(TimelineAsset), false);
                    }
                }

                var counts = AlpsStrings.Tr("convert.row.counts", report.LightingTrackCount, report.ClipCount);
                if (hasShow)
                {
                    counts += "  ·  " + AlpsStrings.Tr("convert.row.converted");
                }

                GUILayout.Label(counts, EditorStyles.miniLabel);

                var approximated = report.CountOf(AlpsConversionSeverity.Approximated);
                var dropped = report.CountOf(AlpsConversionSeverity.Dropped);
                var summary = report.Entries.Count == 0
                    ? AlpsStrings.Tr("convert.report.clean")
                    : AlpsStrings.Tr("convert.summary", approximated, dropped);
                var title = AlpsStrings.Tr(row.Applied ? "convert.row.result" : "convert.row.preview") + ": " + summary;

                var id = director.GetInstanceID();
                var open = _open.Contains(id);
                using (new EditorGUI.DisabledScope(report.Entries.Count == 0))
                {
                    open = EditorGUILayout.Foldout(open && report.Entries.Count > 0, title, true);
                }

                if (open)
                {
                    _open.Add(id);
                    DrawReport(report);
                }
                else
                {
                    _open.Remove(id);
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(report.Entries.Count == 0))
                    {
                        if (GUILayout.Button(AlpsStrings.Tr("convert.copy"), GUILayout.Width(140f)))
                        {
                            EditorGUIUtility.systemCopyBuffer = report.ReportText();
                        }
                    }

                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button(AlpsStrings.Tr(hasShow ? "convert.convertAgain" : "convert.convert"), GUILayout.Width(160f), GUILayout.Height(24f)))
                    {
                        Convert(director, hasShow);
                    }
                }
            }
        }

        private static void DrawReport(AlpsShowConversionResult report)
        {
            string heading = null;
            foreach (var entry in report.Entries)
            {
                var own = entry.IsAboutClip
                    ? AlpsStrings.Tr("convert.report.clip", entry.TrackName, entry.ClipName, entry.Where)
                    : AlpsStrings.Tr("convert.report.track", entry.TrackName);
                if (own != heading)
                {
                    heading = own;
                    GUILayout.Label(heading, EditorStyles.boldLabel);
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    var severity = entry.Severity == AlpsConversionSeverity.Dropped ? "convert.severity.dropped" : "convert.severity.approximated";
                    GUILayout.Label(AlpsStrings.Tr(severity), EditorStyles.miniBoldLabel, GUILayout.Width(90f));
                    GUILayout.Label(entry.Line, EditorStyles.wordWrappedMiniLabel);
                }
            }
        }

        private void Convert(PlayableDirector director, bool hasShow)
        {
            if (hasShow && !EditorUtility.DisplayDialog(
                    AlpsStrings.Tr("convert.again.title"),
                    AlpsStrings.Tr("convert.again.message"),
                    AlpsStrings.Tr("convert.again.ok"),
                    AlpsStrings.Tr("convert.again.cancel")))
            {
                return;
            }

            var result = AlpsShowConverter.Apply(director);
            if (result != null)
            {
                _applied[director.GetInstanceID()] = result;
                if (result.Entries.Count > 0)
                {
                    _open.Add(director.GetInstanceID());
                }
            }

            Refresh();
            GUIUtility.ExitGUI();
        }
    }
}
