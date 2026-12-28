using System;
using System.Reflection;
using UnityEditor;
using UnityEditor.Timeline;
using UnityEngine.Playables;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// Play, pause and the playhead of the ALPS timeline, through the Timeline window's preview of
    /// the show's director: Timeline evaluates the director in its animation mode, so animation
    /// tracks move with the lights and Timeline puts every fixture back when the preview ends. The
    /// window never evaluates a director itself, which would write the animated values into the
    /// scene for good.
    ///
    /// The preview is "attached" while the Timeline window inspects the show's director. Playing
    /// or scrubbing attaches it: the Timeline window is opened when it is closed and pointed at
    /// the director when it shows another, unless it is locked to another Timeline. Unattached,
    /// the playhead is the window's own and moves nothing in the scene.
    /// </summary>
    public sealed class AlpsSequencerTransport
    {
        private static PropertyInfo _stateProperty;
        private static PropertyInfo _previewModeProperty;
        private static bool _reflected;

        private PlayableDirector _pendingDirector;
        private double _pendingTime;
        private bool _pendingPlay;
        private int _pendingFrames;

        /// <summary>Whether the Timeline window previews <paramref name="director"/>.</summary>
        public static bool IsAttached(PlayableDirector director)
        {
            return director != null && TimelineEditor.inspectedDirector == director;
        }

        /// <summary>Whether Timeline plays <paramref name="director"/>'s preview now.</summary>
        public static bool IsPlaying(PlayableDirector director)
        {
            return IsAttached(director) && director.state == PlayState.Playing;
        }

        /// <summary>Whether the Timeline window previews <paramref name="director"/> with its preview on, so the lights show it.</summary>
        public static bool IsPreviewing(PlayableDirector director)
        {
            return IsAttached(director) && (PreviewOn() ?? AnimationMode.InAnimationMode());
        }

        /// <summary>
        /// Shows on the lights what an undo or a redo left, when the Timeline window previews
        /// <paramref name="director"/> with its preview on: the graph is rebuilt, since the clip's
        /// length may be different, and the director evaluated now. Timeline rebuilds a graph only
        /// when its window draws, which it does not while another tab covers it, so the
        /// evaluation does not wait for that. Without the preview on nothing is evaluated, which
        /// would turn it on.
        /// </summary>
        public static void ShowUndo(PlayableDirector director)
        {
            if (!IsPreviewing(director))
            {
                return;
            }

            TimelineEditor.Refresh(RefreshReason.ContentsModified);
            TimelineEditor.Refresh(RefreshReason.SceneNeedsUpdate);
        }

        /// <summary>
        /// Turns the Timeline window's preview of <paramref name="director"/> on again at
        /// <paramref name="directorTime"/>, playing when <paramref name="play"/>, and evaluates it,
        /// for when the Timeline window ended it or lost its graph on a change it was not asked
        /// to act on (<see cref="AlpsPreviewSessionWatcher"/>). Returns false when the Timeline
        /// window no longer shows the director.
        /// </summary>
        public static bool Resume(PlayableDirector director, double directorTime, bool play)
        {
            var window = TimelineEditor.GetWindow();
            if (window == null || !IsAttached(director))
            {
                return false;
            }

            Apply(window, directorTime, play);
            return true;
        }

        /// <summary>Whether the Timeline window's preview is on, or null when that cannot be read.</summary>
        private static bool? PreviewOn()
        {
            Reflect();
            try
            {
                var state = _stateProperty != null ? _stateProperty.GetValue(null) : null;
                if (state != null && _previewModeProperty != null)
                {
                    return (bool)_previewModeProperty.GetValue(state);
                }
            }
            catch (Exception)
            {
                // Read as unknown below.
            }

            return null;
        }

        private static void Reflect()
        {
            if (_reflected)
            {
                return;
            }

            _reflected = true;
            _stateProperty = typeof(TimelineEditor).GetProperty("state", BindingFlags.NonPublic | BindingFlags.Static);
            var stateType = _stateProperty != null ? _stateProperty.PropertyType : null;
            _previewModeProperty = stateType != null ? stateType.GetProperty("previewMode", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
        }

        /// <summary>Whether the Timeline window is open and locked to another Timeline, so it cannot be pointed at <paramref name="director"/>.</summary>
        public static bool IsBlocked(PlayableDirector director)
        {
            var window = TimelineEditor.GetWindow();
            return window != null && window.locked && !IsAttached(director);
        }

        /// <summary>Whether an attach waits for the Timeline window to take the director.</summary>
        public bool IsAttaching => _pendingDirector != null;

        /// <summary>
        /// Moves the playhead to <paramref name="directorTime"/> through the preview, attaching it
        /// first. Returns false when the Timeline window is locked to another Timeline.
        /// </summary>
        public bool Seek(PlayableDirector director, double directorTime)
        {
            return Attach(director, directorTime, false);
        }

        /// <summary>Starts the preview playing from <paramref name="directorTime"/> when it was not attached, else from where it is.</summary>
        public bool Play(PlayableDirector director, double directorTime)
        {
            if (IsAttached(director))
            {
                var window = TimelineEditor.GetWindow();
                if (window == null)
                {
                    return false;
                }

                EnsurePreview(window);
                window.playbackControls.Play();
                return true;
            }

            return Attach(director, directorTime, true);
        }

        public void Pause(PlayableDirector director)
        {
            _pendingPlay = false;
            if (!IsAttached(director))
            {
                return;
            }

            var window = TimelineEditor.GetWindow();
            if (window != null)
            {
                window.playbackControls.Pause();
            }
        }

        /// <summary>
        /// Carries out an attach the Timeline window has not taken yet: it takes a new director on
        /// its next update. Call once per editor update.
        /// </summary>
        public void Update()
        {
            var director = _pendingDirector;
            if (director == null)
            {
                return;
            }

            var window = TimelineEditor.GetWindow();
            if (window == null || (window.locked && !IsAttached(director)) || --_pendingFrames < 0)
            {
                _pendingDirector = null;
                return;
            }

            if (!IsAttached(director))
            {
                window.SetTimeline(director);
                return;
            }

            _pendingDirector = null;
            Apply(window, _pendingTime, _pendingPlay);
        }

        private bool Attach(PlayableDirector director, double directorTime, bool play)
        {
            if (director == null)
            {
                return false;
            }

            if (IsAttached(director))
            {
                var attached = TimelineEditor.GetWindow();
                if (attached == null)
                {
                    return false;
                }

                Apply(attached, directorTime, play);
                return true;
            }

            var window = TimelineEditor.GetOrCreateWindow();
            if (window == null || window.locked)
            {
                return false;
            }

            window.SetTimeline(director);
            if (IsAttached(director))
            {
                Apply(window, directorTime, play);
                return true;
            }

            _pendingDirector = director;
            _pendingTime = directorTime;
            _pendingPlay = play;
            _pendingFrames = 30;
            return true;
        }

        private static void Apply(TimelineEditorWindow window, double directorTime, bool play)
        {
            EnsurePreview(window);
            window.playbackControls.SetCurrentTime(Math.Max(0.0, directorTime));
            TimelineEditor.Refresh(RefreshReason.SceneNeedsUpdate);
            if (play)
            {
                window.playbackControls.Play();
            }
        }

        /// <summary>
        /// Turns the Timeline window's preview on, as its own time ruler does before it moves the
        /// playhead: setting the time alone does not. The switch is internal, so it is reached by
        /// reflection; without it, starting and pausing playback turns the preview on too.
        /// </summary>
        private static void EnsurePreview(TimelineEditorWindow window)
        {
            Reflect();
            try
            {
                var state = _stateProperty != null ? _stateProperty.GetValue(null) : null;
                if (state != null && _previewModeProperty != null)
                {
                    if (!(bool)_previewModeProperty.GetValue(state))
                    {
                        _previewModeProperty.SetValue(state, true);
                    }

                    return;
                }
            }
            catch (Exception)
            {
                // Falls through to the public way below.
            }

            var director = TimelineEditor.inspectedDirector;
            if (director != null && director.state != PlayState.Playing)
            {
                window.playbackControls.Play();
                window.playbackControls.Pause();
            }
        }
    }
}
