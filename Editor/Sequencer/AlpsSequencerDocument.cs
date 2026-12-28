using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Timeline;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// The show the ALPS timeline edits: a director, the show track of the Timeline it plays and
    /// the clip asset holding the sequence. Nothing here is cached past a frame that could hold an
    /// undo: Unity writes an undone asset back into objects it picks (new ones, or the old ones of
    /// a list by place, which then hold another note or track), so the sequence and the Timeline
    /// clip are looked up again every time (<see cref="Sequence"/>, <see cref="Clip"/>), and the
    /// view keeps ids, not objects.
    ///
    /// Every edit is one undo step on the clip asset (<see cref="BeginEdit"/> on pointer down,
    /// <see cref="EndEdit"/> when the edit is done, a drag in between): the sequence as it was is
    /// kept aside at the start and registered as the step only when the edit changed something,
    /// so a click that only selects leaves no empty step behind. The Timeline clip's duration is
    /// fitted to the sequence in the same step, and the preview is told.
    /// </summary>
    public sealed class AlpsSequencerDocument
    {
        public readonly PlayableDirector director;
        public readonly AlpsShowTrack track;
        public readonly AlpsShowClip asset;

        private AlpsSequence _before;
        private string _beforeName;
        private bool _openStep;
        private double _lastPreview = double.NegativeInfinity;
        private bool _previewPending;

        /// <summary>Raised after every edit and undo that changed the sequence.</summary>
        public event Action Changed;

        private AlpsSequencerDocument(PlayableDirector director, AlpsShowTrack track, AlpsShowClip asset, bool readOnly)
        {
            this.director = director;
            this.track = track;
            this.asset = asset;
            ReadOnly = readOnly;
        }

        /// <summary>The show <paramref name="director"/> plays, or null when its Timeline has no show track with a clip.</summary>
        public static AlpsSequencerDocument For(PlayableDirector director)
        {
            var track = AlpsShowTrack.Find(director);
            var asset = track != null ? track.ShowClipAsset : null;
            if (asset == null)
            {
                return null;
            }

            if (asset.sequence == null)
            {
                asset.sequence = new AlpsSequence();
            }

            return new AlpsSequencerDocument(director, track, asset, false);
        }

        /// <summary>
        /// The show of <paramref name="track"/> as <paramref name="director"/> drives it, to be
        /// looked at and not changed: in play mode the director plays a copy of its Timeline
        /// without the show track, which is deleted when play mode ends, so the window shows the
        /// show as it is authored and edits nothing. Null when the track has no show clip.
        /// </summary>
        public static AlpsSequencerDocument ReadOnlyOf(PlayableDirector director, AlpsShowTrack track)
        {
            var asset = track != null ? track.ShowClipAsset : null;
            if (director == null || asset == null || asset.sequence == null)
            {
                return null;
            }

            return new AlpsSequencerDocument(director, track, asset, true);
        }

        /// <summary>Whether the show is only shown (<see cref="ReadOnlyOf"/>): every edit is refused.</summary>
        public bool ReadOnly { get; }

        /// <summary>Whether an edit can start now: not on a show that is only shown, and not while another edit (a drag) is under way.</summary>
        public bool CanEdit => !ReadOnly && !InEdit;

        /// <summary>Whether everything the document needs still exists and still belongs together.</summary>
        public bool IsValid => director != null && track != null && asset != null && track.ShowClipAsset == asset
                               && (ReadOnly || AlpsShowTrack.Find(director) == track);

        public AlpsSequence Sequence
        {
            get
            {
                if (asset == null)
                {
                    return null;
                }

                if (asset.sequence == null)
                {
                    asset.sequence = new AlpsSequence();
                }

                return asset.sequence;
            }
        }

        /// <summary>The Timeline clip that holds the sequence, whose start is sequence time 0.</summary>
        public TimelineClip Clip => track != null ? track.ShowClip : null;

        /// <summary>Sequence seconds of a director time.</summary>
        public double SequenceSeconds(double directorTime)
        {
            var clip = Clip;
            return clip != null ? directorTime - clip.start : directorTime;
        }

        /// <summary>The director time of sequence seconds.</summary>
        public double DirectorTime(double sequenceSeconds)
        {
            var clip = Clip;
            return clip != null ? sequenceSeconds + clip.start : sequenceSeconds;
        }

        public bool InEdit => _before != null;

        /// <summary>Whether the last edit left its undo step open for the next to join (colours picked one after another).</summary>
        public bool StepOpen => _openStep;
        /// <summary>The sequence as it was when the edit under way began, or null without one.</summary>
        public AlpsSequence EditStart => _before;

        /// <summary>
        /// Keeps the sequence as it is now, to register as the undo step should the edit change it.
        /// With <paramref name="join"/> the edit joins the step the last one left open
        /// (<see cref="EndEdit"/> without closing it), else that step is closed first.
        /// </summary>
        public void BeginEdit(string name, bool join = false)
        {
            var sequence = Sequence;
            if (sequence == null || ReadOnly)
            {
                return;
            }

            // An edit under way keeps the sequence as it was before it, so its step still leads
            // back there.
            if (InEdit)
            {
                return;
            }

            // Every edit is a step of its own unless it joins one left open: whatever else the
            // current group holds would be taken back with it, such as the record of what it
            // shows, which the Timeline window adds to the group current when it turns to a
            // director, and taking that back ends its preview.
            if (!(_openStep && join))
            {
                Undo.IncrementCurrentGroup();
            }

            _openStep = false;

            _before = new AlpsSequence(sequence);
            _beforeName = name;
            _lastPreview = double.NegativeInfinity;
        }

        /// <summary>
        /// Ends the edit begun with <see cref="BeginEdit"/>: when <paramref name="changed"/>, the
        /// sequence as it was becomes one undo step named <paramref name="name"/> (or the name it
        /// began with), the clip's duration is fitted and the preview is told. With
        /// <paramref name="closeStep"/> off the next edit (a target set right after) joins the step.
        /// </summary>
        public void EndEdit(bool changed, string name = null, bool closeStep = true)
        {
            var before = _before;
            _before = null;
            if (!changed || before == null || asset == null)
            {
                return;
            }

            // An edit that came back to where it started (a drag let go where it was taken, a
            // repeat of none on a note that does not repeat) leaves no step that undoes nothing.
            if (before.SameAs(asset.sequence))
            {
                return;
            }

            var undoName = name ?? _beforeName ?? "Edit ALPS Timeline";
            var after = asset.sequence;
            asset.sequence = before;
            Undo.RegisterCompleteObjectUndo(asset, undoName);
            asset.sequence = after;
            EditorUtility.SetDirty(asset);

            var durationChanged = FitDuration(undoName);
            Undo.SetCurrentGroupName(undoName);
            if (closeStep)
            {
                Undo.IncrementCurrentGroup();
            }
            else
            {
                _openStep = true;
            }

            NotifyPreview(durationChanged);
            Changed?.Invoke();
        }

        /// <summary>Drops an edit that is not to be kept, putting the sequence back as it was.</summary>
        public void CancelEdit()
        {
            if (_before != null && asset != null)
            {
                asset.sequence = _before;
            }

            _before = null;
        }

        /// <summary>
        /// Forgets an edit under way without putting anything back, for when an undo changed the
        /// sequence in the middle of a drag: what the undo left is what stays.
        /// </summary>
        public void DiscardEdit()
        {
            _before = null;
        }

        /// <summary>
        /// One edit as one undo step: <paramref name="edit"/> says whether it changed anything.
        /// <paramref name="closeStep"/> off leaves the step open for the next edit made with
        /// <paramref name="join"/>, as colours picked one after another in the colour picker.
        /// </summary>
        public bool Edit(string name, Func<AlpsSequence, bool> edit, bool closeStep = true, bool join = false)
        {
            // A command while a drag goes on (a key, a menu) would take the drag's undo step for
            // its own; one on a show that is only shown would change what play mode does not keep.
            if (!CanEdit || Sequence == null)
            {
                return false;
            }

            BeginEdit(name, join);
            var changed = false;
            try
            {
                changed = edit(Sequence);
            }
            finally
            {
                EndEdit(changed, name, closeStep);
            }

            return changed;
        }

        /// <summary>
        /// Tells the preview the sequence changed in the middle of an edit, so the lights follow
        /// a note, a slider or a marker while it is dragged; the undo step comes when the edit
        /// ends. A show that takes long to compile is told no more often than twice its compile
        /// time, so the drag itself stays smooth; the end of the edit always tells it.
        /// </summary>
        public void PreviewNow()
        {
            var now = EditorApplication.timeSinceStartup;
            if (now - _lastPreview < 2.0 * AlpsPreviewDriver.LastCompileSeconds)
            {
                _previewPending = true;
                return;
            }

            _previewPending = false;
            _lastPreview = now;
            NotifyPreview(false);
        }

        /// <summary>Tells the preview what a throttled <see cref="PreviewNow"/> held back, once its time has come. The window calls it every editor update.</summary>
        public void FlushPreview()
        {
            if (_previewPending)
            {
                PreviewNow();
            }
        }

        /// <summary>
        /// Points a track of the sequence at <paramref name="target"/>: an edit of the director
        /// (the exposed reference) and of the clip asset (a new exposed name), one undo step.
        /// With <paramref name="closeStep"/> off the step stays open for the next target set, so
        /// the targets of several tracks made at once are one step.
        /// </summary>
        public bool SetTarget(AlpsSequenceTrack sequenceTrack, AlpsTarget target, bool closeStep = true)
        {
            if (director == null || asset == null || sequenceTrack == null || !CanEdit || !CanTarget(target))
            {
                return false;
            }

            const string undoName = "Set ALPS Track Target";
            if (_openStep)
            {
                _openStep = false;
            }
            else
            {
                // A step of its own, as an edit is (BeginEdit).
                Undo.IncrementCurrentGroup();
            }

            // Recording the director's properties does not bring an exposed reference back on
            // undo (SetReferenceValue writes a table the property diff misses), so the whole
            // director is recorded.
            Undo.RegisterCompleteObjectUndo(director, undoName);
            Undo.RecordObject(asset, undoName);
            AlpsShowTrack.SetTarget(director, Sequence, sequenceTrack, target);
            EditorUtility.SetDirty(director);
            EditorUtility.SetDirty(asset);
            Undo.SetCurrentGroupName(undoName);
            if (closeStep)
            {
                Undo.IncrementCurrentGroup();
            }
            else
            {
                _openStep = true;
            }

            NotifyPreview(true);
            Changed?.Invoke();
            return true;
        }

        /// <summary>
        /// Whether a track can drive <paramref name="target"/> (null clears it): an object of the
        /// director's own scene. A prefab asset would be written into the director's table of
        /// references and played as an asset, and an object of another scene is a reference
        /// Unity drops when the scene is saved.
        /// </summary>
        public bool CanTarget(AlpsTarget target)
        {
            if (target == null)
            {
                return true;
            }

            return director != null && !EditorUtility.IsPersistent(target) && target.gameObject.scene == director.gameObject.scene;
        }

        /// <summary>The target a track of the sequence drives, as the director resolves it.</summary>
        public AlpsTarget TargetOf(AlpsSequenceTrack sequenceTrack)
        {
            return AlpsShowTrack.ResolveTarget(director, sequenceTrack);
        }

        /// <summary>How many fixtures a track of the sequence drives: 1 without a target, so a note still counts one order position.</summary>
        public int FixtureCount(AlpsSequenceTrack sequenceTrack)
        {
            var target = TargetOf(sequenceTrack);
            if (target == null)
            {
                return 1;
            }

            var count = target.Fixtures().Count;
            return Math.Max(1, count);
        }

        /// <summary>Writes window state into the sequence without an undo step (the zoom, which is a view of the show rather than part of it).</summary>
        public void SetQuietly(Action<AlpsSequence> set)
        {
            var sequence = Sequence;
            if (sequence == null || ReadOnly)
            {
                return;
            }

            set(sequence);
            EditorUtility.SetDirty(asset);
        }

        /// <summary>
        /// Called after an undo or redo. The lights show it through the preview session watcher,
        /// which sees every undo, the window open or not.
        /// </summary>
        public void AfterUndo()
        {
            _previewPending = false;
            Changed?.Invoke();
        }

        private bool FitDuration(string undoName)
        {
            var clip = Clip;
            if (clip == null)
            {
                return false;
            }

            var duration = Sequence.DurationSeconds();
            if (Math.Abs(clip.duration - duration) <= 1e-9)
            {
                return false;
            }

            Undo.RecordObject(track, undoName);
            var changed = AlpsShowTrack.FitDuration(clip);
            EditorUtility.SetDirty(track);
            return changed;
        }

        /// <summary>
        /// Tells the preview the show changed: the driver recompiles, and the Timeline window
        /// evaluates again now, rebuilding its graph too when the clip's length changed. The two
        /// are asked for apart, since a rebuild waits for the Timeline window to draw, which it
        /// does not while another tab covers it.
        /// </summary>
        private void NotifyPreview(bool rebuild)
        {
            _previewPending = false;
            AlpsPreviewDriver.MarkDirty();
            if (TimelineEditor.inspectedDirector == director && director != null)
            {
                if (rebuild)
                {
                    TimelineEditor.Refresh(RefreshReason.ContentsModified);
                }

                TimelineEditor.Refresh(RefreshReason.SceneNeedsUpdate | RefreshReason.WindowNeedsRedraw);
            }
        }

        // --- Finding shows ---

        /// <summary>Every director of the open scenes whose Timeline has a show (a show track with its clip), in Hierarchy order.</summary>
        public static List<PlayableDirector> DirectorsWithShows()
        {
            var result = new List<PlayableDirector>();
            foreach (var director in AllDirectors())
            {
                if (AlpsShowTrack.FindClipAsset(director) != null)
                {
                    result.Add(director);
                }
            }

            return result;
        }

        /// <summary>Every director of the open scenes, in Hierarchy order, inactive ones included; prefab assets left out.</summary>
        public static List<PlayableDirector> AllDirectors()
        {
            var result = new List<PlayableDirector>();
            for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (!scene.isLoaded)
                {
                    continue;
                }

                foreach (var root in scene.GetRootGameObjects())
                {
                    result.AddRange(root.GetComponentsInChildren<PlayableDirector>(true));
                }
            }

            return result;
        }

        /// <summary>
        /// Gives <paramref name="director"/> a show: a show track with its one clip on the Timeline
        /// it plays, and first a Timeline asset under the shows folder when it plays none; a show
        /// track that lost its clip gets a new one. One undo step, but for the asset, which stays.
        /// Nothing in play mode, where the director plays a copy that is deleted when it ends.
        /// </summary>
        public static AlpsSequencerDocument CreateShow(PlayableDirector director)
        {
            if (director == null || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return null;
            }

            const string undoName = "Create ALPS Show";
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(undoName);
            var group = Undo.GetCurrentGroup();

            var timeline = director.playableAsset as TimelineAsset;
            if (timeline == null)
            {
                AlpsShowSetup.EnsureFolder(AlpsTimelineSetup.ShowsFolder);
                var path = AssetDatabase.GenerateUniqueAssetPath(AlpsTimelineSetup.ShowsFolder + "/" + SafeName(director.name) + ".playable");
                timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                AssetDatabase.CreateAsset(timeline, path);
                Undo.RecordObject(director, undoName);
                director.playableAsset = timeline;
                EditorUtility.SetDirty(director);
            }

            var existing = AlpsShowTrack.Find(timeline);
            if (existing == null)
            {
                // Timeline registers the track and the clip it creates with undo itself.
                Undo.RecordObject(timeline, undoName);
                AlpsShowTrack.CreateIn(timeline);
                EditorUtility.SetDirty(timeline);
                if (AssetDatabase.Contains(timeline))
                {
                    AssetDatabase.SaveAssets();
                }
            }
            else if (existing.ShowClipAsset == null)
            {
                // The first show track is the one that plays, so it gets its clip back.
                Undo.RecordObject(existing, undoName);
                var clip = existing.CreateClip<AlpsShowClip>();
                clip.displayName = existing.name;
                clip.start = 0.0;
                AlpsShowTrack.FitDuration(clip);
                EditorUtility.SetDirty(existing);
                if (AssetDatabase.Contains(timeline))
                {
                    AssetDatabase.SaveAssets();
                }
            }

            Undo.CollapseUndoOperations(group);
            Undo.IncrementCurrentGroup();
            AlpsPreviewDriver.MarkDirty();
            if (TimelineEditor.inspectedDirector == director)
            {
                TimelineEditor.Refresh(RefreshReason.ContentsAddedOrRemoved);
            }

            return For(director);
        }

        private static string SafeName(string name)
        {
            foreach (var invalid in System.IO.Path.GetInvalidFileNameChars())
            {
                name = name.Replace(invalid, '_');
            }

            return string.IsNullOrEmpty(name) ? "Show" : name;
        }
    }
}
