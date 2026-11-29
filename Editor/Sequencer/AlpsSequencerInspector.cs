using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// The right hand pane of the ALPS timeline, the inspector: with nothing
    /// selected the card of the track last touched and the catalog that adds a lane to it; with
    /// notes selected a notice when there are several, the card of the group they are, the
    /// clip card (times, fades, lag, repeat), how fixtures are counted, a card per effect kind
    /// in the selection and the catalog that adds a note of another kind over their stretch.
    ///
    /// Every control writes only its own value to every selected note, and shows a dash where
    /// they differ. An edit is one undo step through the view; a
    /// slider dragged is one step for the whole drag, and the lights follow while it moves. The
    /// pane is built again after every edit, undo and change of selection, keeping where it was
    /// scrolled and which cards are folded.
    /// </summary>
    public sealed partial class AlpsSequencerInspector : VisualElement
    {
        [Flags]
        private enum ChangeFlags
        {
            None = 0,
            /// <summary>The notes cover what they now lie over: their start, length or times changed.</summary>
            Resolve = 1,
            /// <summary>The pane is not built again afterwards, for a control that shows its own result (a palette whose colour picker is open).</summary>
            NoRebuild = 2,
        }

        /// <summary>The notes a group of controls writes to, held by id since an undo writes new objects.</summary>
        private sealed class Scope
        {
            public readonly List<int> ids;

            public Scope(IEnumerable<AlpsNote> notes)
            {
                ids = notes.Select(note => note.id).ToList();
            }

            public List<AlpsNote> Notes(AlpsSequence sequence)
            {
                var notes = new List<AlpsNote>();
                foreach (var id in ids)
                {
                    var note = sequence.FindNote(id);
                    if (note != null)
                    {
                        notes.Add(note);
                    }
                }

                return notes;
            }
        }

        /// <summary>The parameters an effect card copied, for pasting onto notes of the same kind.</summary>
        private sealed class EffectClip
        {
            public AlpsEffectKind kind;
            public AlpsNoteEffect effect;
        }

        private static readonly AlpsEffectKind[] Kinds =
        {
            AlpsEffectKind.Move, AlpsEffectKind.Cone, AlpsEffectKind.Color, AlpsEffectKind.Brightness,
            AlpsEffectKind.Flicker, AlpsEffectKind.Gobo, AlpsEffectKind.Laser,
        };

        private static readonly string[] Duplicate =
        {
            "M7 9.667a2.667 2.667 0 0 1 2.667 -2.667h8.666a2.667 2.667 0 0 1 2.667 2.667v8.666a2.667 2.667 0 0 1 -2.667 2.667h-8.666a2.667 2.667 0 0 1 -2.667 -2.667l0 -8.666",
            "M4.012 16.737a2 2 0 0 1 -1.012 -1.737v-10c0 -1.1 .9 -2 2 -2h10c.75 0 1.158 .385 1.5 1",
            "M11 14h6",
            "M14 11v6",
        };

        private static EffectClip _effectClip;

        private readonly AlpsSequencerView _view;
        private readonly IAlpsSequencerHost _host;
        private readonly ScrollView _scroll;
        private readonly VisualElement _content;
        private readonly Dictionary<string, bool> _folded = new Dictionary<string, bool>();
        private readonly Dictionary<string, int> _paletteSelection = new Dictionary<string, int>();
        private bool _goboPickerOpen;
        private bool _rebuildPending;
        private int _suppressRebuild;
        private bool _dragging;
        private bool _dragChanged;
        private Scope _dragScope;
        private List<AlpsNote> _dragNotes;
        private bool _firstCard;

        public AlpsSequencerInspector(AlpsSequencerView view, IAlpsSequencerHost host)
        {
            _view = view;
            _host = host;
            name = "alps-seq-inspector-content";
            AddToClassList("alps-seq-insp");
            style.flexGrow = 1f;

            _scroll = new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            _scroll.AddToClassList("alps-seq-insp__scroll");
            Add(_scroll);
            _content = new VisualElement { name = "alps-seq-inspector-body" };
            _content.AddToClassList("alps-seq-insp__content");
            _scroll.Add(_content);

            // The view refreshes after every edit and undo; a selection can also change on its own.
            if (host.State != null)
            {
                host.State.SelectionChanged += RequestRebuild;
                RegisterCallback<DetachFromPanelEvent>(_ => host.State.SelectionChanged -= RequestRebuild);
                RegisterCallback<AttachToPanelEvent>(_ =>
                {
                    host.State.SelectionChanged -= RequestRebuild;
                    host.State.SelectionChanged += RequestRebuild;
                });
            }
        }

        private AlpsSequence Sequence => _host.Document != null ? _host.Document.Sequence : null;

        private AlpsSequencerState State => _host.State;

        private float Grid => AlpsSequenceEditing.Grid(Sequence);

        /// <summary>Forgets the parameters an effect card copied.</summary>
        internal static void ClearClipboard()
        {
            _effectClip = null;
        }

        /// <summary>Scrolls the pane so <paramref name="element"/> is in view.</summary>
        internal void ScrollIntoView(VisualElement element)
        {
            _scroll.ScrollTo(element);
        }

        /// <summary>Whether a slider of the pane is being dragged, the edit it makes still open.</summary>
        internal bool Dragging => _dragging;

        /// <summary>The column the cards are laid out in, inside the pane's scroll view. The layout audit measures it.</summary>
        internal VisualElement Content => _content;

        // --- Building ---

        /// <summary>Builds the pane again soon, once for any number of requests in a frame.</summary>
        public void RequestRebuild()
        {
            if (_suppressRebuild > 0 || _rebuildPending)
            {
                return;
            }

            _rebuildPending = true;
            schedule.Execute(() =>
            {
                _rebuildPending = false;

                // A slider dragged keeps its pane, and a sweep builds it once for what it ends on.
                if (_dragging || _view.Sweeping)
                {
                    RequestRebuild();
                    return;
                }

                Rebuild();
            });
        }

        /// <summary>Builds the pane for the selection and the row last touched, now.</summary>
        public void Rebuild()
        {
            _rebuildPending = false;
            var offset = _scroll.scrollOffset;
            _content.Clear();
            _firstCard = true;
            var sequence = Sequence;
            if (sequence != null)
            {
                var notes = State.SelectedNotes(sequence);
                if (notes.Count > 0)
                {
                    BuildSelection(sequence, notes);
                }
                else
                {
                    var track = State.ActiveRow.IsSet ? sequence.FindTrack(State.ActiveRow.track) : null;
                    if (track != null)
                    {
                        BuildTrack(sequence, track);
                    }
                }
            }

            if (_content.childCount == 0)
            {
                var hint = new Label(AlpsStrings.Tr("seq.inspector.hint"));
                hint.AddToClassList("alps-seq-insp__empty");
                _content.Add(hint);
            }

            // The new content is laid out before the offset can be given back.
            if (offset.y > 0f)
            {
                _scroll.schedule.Execute(() => _scroll.scrollOffset = offset);
            }
        }

        // --- Edits ---

        /// <summary>
        /// One edit of <paramref name="scope"/>'s notes, as one undo step, or as part of the drag
        /// of a slider while one goes on, which the lights and the timeline follow as it moves.
        /// </summary>
        private void Change(string undoName, Scope scope, Action<AlpsSequence, List<AlpsNote>> apply, ChangeFlags flags = ChangeFlags.None)
        {
            bool Edit(AlpsSequence sequence)
            {
                var notes = scope != null ? scope.Notes(sequence) : new List<AlpsNote>();
                if (scope != null && notes.Count == 0)
                {
                    return false;
                }

                apply(sequence, notes);
                if ((flags & ChangeFlags.Resolve) != 0)
                {
                    // The notes edited, which the selection may no longer be when a typed value
                    // commits as the focus leaves it for another note.
                    State.ResolveOnCommit(notes.Select(note => note.id));
                }

                return true;
            }

            if (_dragging)
            {
                // The notes are looked up once per drag: nothing joins or leaves the sequence
                // while it goes on, and a lookup per move would cost what the whole show holds.
                var sequence = Sequence;
                if (sequence == null)
                {
                    return;
                }

                if (_dragNotes == null || _dragScope != scope)
                {
                    _dragScope = scope;
                    _dragNotes = scope != null ? scope.Notes(sequence) : new List<AlpsNote>();
                }

                var notes = _dragNotes;
                if (scope != null && notes.Count == 0)
                {
                    return;
                }

                apply(sequence, notes);
                if ((flags & ChangeFlags.Resolve) != 0)
                {
                    State.ResolveOnCommit(notes.Select(note => note.id));
                }

                _dragChanged = true;
                _view.PreviewEdit(scope != null ? notes : null);
                return;
            }

            var quiet = (flags & ChangeFlags.NoRebuild) != 0;
            if (quiet)
            {
                _suppressRebuild++;
            }

            try
            {
                _view.Edit(undoName, Edit);
            }
            finally
            {
                if (quiet)
                {
                    _suppressRebuild--;
                }
            }
        }

        /// <summary>
        /// Makes the drag of <paramref name="field"/>'s slider one edit: the sequence as it was
        /// when the thumb was taken becomes the undo step when it is let go.
        /// </summary>
        private void Continuous(VisualElement field, string undoName)
        {
            // A field is a composite: what is pressed inside it reaches it as the field itself,
            // so the press is told from where it is.
            field.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (evt.button == 0 && OnTrack(field, evt.position))
                {
                    BeginDrag(undoName);
                }
            }, TrickleDown.TrickleDown);
            field.RegisterCallback<PointerUpEvent>(_ => EndDrag(), TrickleDown.TrickleDown);
            field.RegisterCallback<PointerCaptureOutEvent>(_ => EndDrag(), TrickleDown.TrickleDown);
        }

        /// <summary>Whether <paramref name="position"/> lies on a slider track of <paramref name="field"/>, its thumbs' overhang included.</summary>
        private static bool OnTrack(VisualElement field, Vector2 position)
        {
            foreach (var track in field.Query<AlpsSliderTrack>().ToList())
            {
                var bounds = track.worldBound;
                bounds.xMin -= 6f;
                bounds.xMax += 6f;
                if (bounds.Contains(position))
                {
                    return true;
                }
            }

            return false;
        }

        private void BeginDrag(string undoName)
        {
            EndDrag();
            if (!_view.BeginDragEdit(undoName))
            {
                return;
            }

            _dragging = true;
            _dragChanged = false;
            _dragScope = null;
            _dragNotes = null;
        }

        /// <summary>Lets go of a slider's drag without a step, as after an undo in the middle of it.</summary>
        internal void AbortDrag()
        {
            _dragging = false;
            _dragChanged = false;
            _dragScope = null;
            _dragNotes = null;
        }

        private void EndDrag()
        {
            if (!_dragging)
            {
                return;
            }

            _dragging = false;
            _view.EndDragEdit(_dragChanged);
        }

        // --- Binding controls to the notes ---

        private static PropertyInfo _leafTarget;
        private static bool _leafReflected;

        /// <summary>
        /// Whether a change reaching <paramref name="field"/> is its own and not one of the boxes
        /// inside it. A field is a composite, so an inner box's change reaches it as the field's
        /// (UI Toolkit retargets it); the element it started at is internal, so it is read by
        /// reflection, with the target as the fallback.
        /// </summary>
        internal static bool IsOwnChange(EventBase evt, VisualElement field)
        {
            if (!_leafReflected)
            {
                _leafReflected = true;
                _leafTarget = typeof(EventBase).GetProperty("leafTarget", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            }

            var leaf = _leafTarget != null ? _leafTarget.GetValue(evt) as VisualElement : null;
            return (leaf ?? evt.target as VisualElement) == field;
        }

        private static bool Same<T>(T a, T b)
        {
            if (a is float x && b is float y)
            {
                return Mathf.Abs(x - y) <= 1e-6f;
            }

            return EqualityComparer<T>.Default.Equals(a, b);
        }

        /// <summary>
        /// Shows what <paramref name="get"/> reads on the first of the notes, a dash when the others
        /// differ, and writes what the control is set to into every one of them.
        /// </summary>
        private TField Bind<TField, T>(TField field, Scope scope, string undoName, Func<AlpsNote, T> get, Action<AlpsNote, T> set,
            ChangeFlags flags = ChangeFlags.None, Action<AlpsSequence, List<AlpsNote>> after = null)
            where TField : BaseField<T>
        {
            var notes = scope.Notes(Sequence);
            if (notes.Count == 0)
            {
                return field;
            }

            var first = get(notes[0]);
            field.SetValueWithoutNotify(first);
            field.showMixedValue = notes.Skip(1).Any(note => !Same(get(note), first));
            field.RegisterValueChangedCallback(evt =>
            {
                // A field's inner boxes report their own changes, which reach it as well.
                if (!IsOwnChange(evt, field))
                {
                    return;
                }

                var value = evt.newValue;
                Change(undoName, scope, (sequence, targets) =>
                {
                    foreach (var note in targets)
                    {
                        set(note, value);
                    }

                    after?.Invoke(sequence, targets);
                }, flags);
            });
            return field;
        }

        private AlpsValueSlider Slider(string label, Vector2 limit, string unit, string format, Scope scope, string undoName,
            Func<AlpsNote, float> get, Action<AlpsNote, float> set, ChangeFlags flags = ChangeFlags.None)
        {
            var slider = new AlpsValueSlider(label, limit, unit, format);
            Bind(slider, scope, undoName, get, set, flags);
            Continuous(slider, undoName);
            return slider;
        }

        private AlpsStepper Stepper(string label, string unit, float step, float min, float max, Scope scope, string undoName,
            Func<AlpsNote, float> get, Action<AlpsNote, float> set, ChangeFlags flags = ChangeFlags.None, Action<AlpsSequence, List<AlpsNote>> after = null)
        {
            var stepper = new AlpsStepper(label, unit, step) { Minimum = min, Maximum = max };
            return Bind(stepper, scope, undoName, get, set, flags, after);
        }

        private AlpsNumberBox Number(string unit, string format, float min, float max, Scope scope, string undoName,
            Func<AlpsNote, float> get, Action<AlpsNote, float> set, ChangeFlags flags = ChangeFlags.None, Action<AlpsSequence, List<AlpsNote>> after = null)
        {
            var box = new AlpsNumberBox(unit, format) { Limit = new Vector2(min, max) };
            return Bind(box, scope, undoName, get, set, flags, after);
        }

        private AlpsToggleSwitch Toggle(string label, Scope scope, string undoName, Func<AlpsNote, bool> get, Action<AlpsNote, bool> set)
        {
            return Bind(new AlpsToggleSwitch(label), scope, undoName, get, set);
        }

        private AlpsSegmentedControl Segments(string label, string[] options, Scope scope, string undoName,
            Func<AlpsNote, int> get, Action<AlpsNote, int> set, ChangeFlags flags = ChangeFlags.None, Action<AlpsSequence, List<AlpsNote>> after = null)
        {
            return Bind(new AlpsSegmentedControl(label, options), scope, undoName, get, set, flags, after);
        }

        /// <summary>Tabs that pick a motion: labels only, so the icons the control makes room for are hidden.</summary>
        private AlpsTabControl Tabs(string[] options, Scope scope, string undoName, Func<AlpsNote, int> get, Action<AlpsNote, int> set,
            Action<AlpsSequence, List<AlpsNote>> after = null)
        {
            var tabs = new AlpsTabControl(options.Select(option => (option, new string[0])).ToArray());
            tabs.Query<AlpsVectorIcon>().ForEach(icon => icon.style.display = DisplayStyle.None);
            return Bind(tabs, scope, undoName, get, set, ChangeFlags.None, after);
        }

        /// <summary>A row of a label and controls of its own.</summary>
        private static VisualElement Row(string label, string tooltip = null)
        {
            var row = new VisualElement { tooltip = tooltip };
            row.AddToClassList("alps-row");
            row.AddToClassList("alps-seq-insp__row");
            var text = new Label(label ?? string.Empty);
            text.AddToClassList("alps-row__label");
            row.Add(text);
            return row;
        }

        /// <summary>A word between the controls of a row.</summary>
        private static Label Unit(string text)
        {
            var label = new Label(text);
            label.AddToClassList("alps-seq-insp__unit");
            return label;
        }

        /// <summary>A line under an effect's settings that says what keeps its time.</summary>
        private static Label Hint(string text)
        {
            var label = new Label(text);
            label.AddToClassList("alps-seq-insp__hint");
            return label;
        }

        private static VisualElement Grow()
        {
            var grow = new VisualElement();
            grow.AddToClassList("alps-seq-insp__grow");
            return grow;
        }

        private static Button TextButton(string text, Action action, bool enabled = true, string tooltip = null)
        {
            var button = new Button(action) { text = text, tooltip = tooltip };
            button.AddToClassList("alps-seq__button");
            button.AddToClassList("alps-seq-insp__button");
            button.SetEnabled(enabled);
            return button;
        }

        /// <summary>A card that remembers whether it is folded, the first of the pane without the space above it.</summary>
        private AlpsEffectCard Card(string key, string title, string description, bool actions = false, bool delete = true)
        {
            var card = new AlpsEffectCard(title, description, actions, delete) { name = "alps-seq-card-" + key };
            if (_firstCard)
            {
                card.AddToClassList("alps-seq-insp__first");
                _firstCard = false;
            }

            if (_folded.TryGetValue(key, out var folded) && folded)
            {
                card.Expanded = false;
            }

            card.ExpandedChanged += expanded => _folded[key] = !expanded;
            _content.Add(card);
            return card;
        }

        /// <summary>An icon on the right of a card's header, like the card's own copy and delete.</summary>
        private static void CardAction(AlpsEffectCard card, string[] icon, string tooltip, Action action, bool danger = false)
        {
            var actions = card.Q(className: "alps-card__actions");
            var button = new AlpsVectorIcon
            {
                tooltip = tooltip,
                IconColor = danger ? new Color(0.910f, 0.647f, 0.647f) : new Color(0.918f, 0.918f, 0.918f),
                StrokeWidth = 2f,
                pickingMode = PickingMode.Position,
            };
            button.SetPaths(icon);
            button.AddToClassList("alps-iconbutton");
            button.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (evt.button == 0)
                {
                    action();
                }

                evt.StopPropagation();
            });
            actions.Add(button);
        }

        private void Divider()
        {
            var divider = new VisualElement();
            divider.AddToClassList("alps-divider");
            divider.AddToClassList("alps-seq-insp__divider");
            _content.Add(divider);
        }

        /// <summary>The add effect catalog: a tile per kind, which <paramref name="pick"/> adds.</summary>
        private void Catalog(IEnumerable<AlpsEffectKind> kinds, Action<AlpsEffectKind> pick)
        {
            var offer = kinds.ToList();
            if (offer.Count == 0)
            {
                return;
            }

            Divider();
            var holder = new VisualElement { name = "alps-seq-catalog" };
            holder.AddToClassList("alps-add");
            holder.AddToClassList("alps-seq-insp__catalog");
            var list = AlpsCatalogPanel.Build(holder, AlpsStrings.Tr("addEffect.title"));
            foreach (var kind in offer)
            {
                var chosen = kind;
                var item = AlpsCatalogPanel.Item(AlpsEffectThumbnail.Build(kind), AlpsSequencerView.KindName(kind), Description(kind));
                item.name = "alps-seq-catalog-" + kind;
                item.RegisterCallback<PointerDownEvent>(evt =>
                {
                    if (evt.button == 0)
                    {
                        pick(chosen);
                    }
                });
                list.Add(item);
            }

            _content.Add(holder);
        }

        /// <summary>What an effect kind does, in a sentence for its card and its catalog tile.</summary>
        public static string Description(AlpsEffectKind kind)
        {
            return AlpsStrings.Tr("seq.effect." + kind.ToString().ToLowerInvariant() + ".desc");
        }

        /// <summary>Whether a lane or a note of <paramref name="kind"/> is offered for <paramref name="target"/>: a laser only where one plays it.</summary>
        public static bool Offers(AlpsEffectKind kind, AlpsTarget target)
        {
            return kind != AlpsEffectKind.Laser || target != null && target.HasLaser();
        }

        private static string Path(AlpsTarget target)
        {
            if (target == null)
            {
                return null;
            }

            var path = target.name;
            for (var parent = target.transform.parent; parent != null; parent = parent.parent)
            {
                path = parent.name + " › " + path;
            }

            return path;
        }

        // --- Track ---

        private void BuildTrack(AlpsSequence sequence, AlpsSequenceTrack track)
        {
            var id = track.id;
            var index = sequence.TrackIndex(id);
            var target = _host.Document.TargetOf(track);
            var card = Card("track", AlpsStrings.Tr("seq.insp.track.title"), AlpsStrings.Tr("seq.insp.track.desc"));
            CardAction(card, AlpsIcons.Trash, AlpsStrings.Tr("seq.menu.deleteTrack"), () => _view.RemoveTrackById(id), true);

            var targetRow = Row(AlpsStrings.Tr("seq.insp.track.target"));
            var field = new ObjectField { objectType = typeof(AlpsTarget), allowSceneObjects = true, name = "alps-seq-insp-target" };
            field.AddToClassList("alps-seq-insp__object");
            field.SetValueWithoutNotify(target);
            field.tooltip = (Path(target) ?? AlpsStrings.Tr("seq.insp.track.noTarget")) + "\n" + AlpsStrings.Tr("seq.track.target.tip");
            field.RegisterValueChangedCallback(evt => _view.SetTargetById(id, evt.newValue as AlpsTarget));
            targetRow.Add(field);
            card.Body.Add(targetRow);

            var effects = Row(AlpsStrings.Tr("seq.insp.track.effects"));
            var tags = new VisualElement();
            tags.AddToClassList("alps-seq-insp__tags");
            foreach (var kind in Kinds.Where(track.HasLane))
            {
                tags.Add(KindTag(kind));
            }

            if (tags.childCount == 0)
            {
                tags.Add(Unit(AlpsStrings.Tr("seq.insp.track.noEffects")));
            }

            effects.Add(tags);
            card.Body.Add(effects);

            var order = Row(AlpsStrings.Tr("seq.insp.track.order"), AlpsStrings.Tr("seq.insp.track.order.tip"));
            order.Add(Unit(AlpsStrings.Tr("seq.insp.track.place", index + 1, sequence.tracks.Count)));
            order.Add(TextButton(AlpsStrings.Tr("seq.insp.track.up"), () => _view.MoveTrack(id, index - 1), index > 0));
            order.Add(TextButton(AlpsStrings.Tr("seq.insp.track.down"), () => _view.MoveTrack(id, index + 1), index < sequence.tracks.Count - 1));
            card.Body.Add(order);

            Catalog(Kinds.Where(kind => !track.HasLane(kind) && Offers(kind, target)), kind => _view.AddLane(id, kind));
        }

        private static VisualElement KindTag(AlpsEffectKind kind)
        {
            var tag = new VisualElement();
            tag.AddToClassList("alps-seq-insp__tag");
            var chip = new VisualElement();
            chip.AddToClassList("alps-seq-insp__tag-chip");
            chip.style.backgroundColor = AlpsSequencerView.KindColor(kind);
            tag.Add(chip);
            tag.Add(new Label(AlpsSequencerView.KindName(kind)));
            return tag;
        }

        // --- Selection ---

        private static bool HasFade(AlpsNote note)
        {
            return note.fadeIn > 0f || note.UsesFadeOut && note.fadeOut > 0f;
        }

        private void BuildSelection(AlpsSequence sequence, List<AlpsNote> notes)
        {
            var shown = notes[0];
            var all = new Scope(notes);
            var tracks = notes.Select(note => note.track).Distinct().Select(sequence.FindTrack).Where(track => track != null).ToList();

            if (notes.Count > 1)
            {
                var notice = new HelpBox(AlpsStrings.Tr("seq.insp.multi", notes.Count, AlpsMixedField.MixedText), HelpBoxMessageType.Info)
                {
                    name = "alps-seq-insp-notice",
                };
                notice.AddToClassList("alps-multi-notice");
                notice.AddToClassList("alps-seq-insp__notice");
                _content.Add(notice);
            }

            var start = notes.Min(note => note.start);
            var end = notes.Max(note => note.End);
            var group = State.SelectedGroup(sequence);
            if (group != null)
            {
                BuildGroup(sequence, group);
            }

            BuildClip(sequence, notes, all, tracks);
            BuildOrder(all);
            Divider();
            foreach (var kind in Kinds)
            {
                var ofKind = notes.Where(note => note.kind == kind).ToList();
                if (ofKind.Count > 0)
                {
                    BuildEffect(sequence, kind, ofKind);
                }
            }

            if (tracks.Count == 1)
            {
                var track = tracks[0];
                var target = _host.Document.TargetOf(track);
                var trackId = track.id;
                var offer = Kinds.Where(kind => Offers(kind, target) && !sequence.notes.Any(note =>
                    note != null && note.track == trackId && note.kind == kind && note.start < end - 1e-6f && start < note.End - 1e-6f));
                Catalog(offer, kind => AddNoteOver(trackId, kind, start, end, shown.id));
            }
        }

        /// <summary>The catalog under a selection: a note of another kind over the selected stretch, counted as the shown note counts.</summary>
        private void AddNoteOver(int trackId, AlpsEffectKind kind, float start, float end, int shownId)
        {
            _view.Edit("Add ALPS Note", sequence =>
            {
                var track = sequence.FindTrack(trackId);
                if (track == null)
                {
                    return false;
                }

                var shown = sequence.FindNote(shownId);
                var note = sequence.AddNote(track, kind, start, AlpsSequenceEditing.Rnd(end - start), AlpsNoteEffect.Create(kind));
                if (shown != null)
                {
                    note.lag = shown.lag;
                    note.fixtureGroupSize = shown.fixtureGroupSize;
                    note.order = shown.order;
                    note.symmetric = shown.symmetric;
                }

                track.expanded = true;
                AlpsSequenceEditing.Resolve(sequence, new HashSet<int> { note.id });
                State.AddToSelection(new[] { note.id });
                return true;
            });
        }

        // --- Group ---

        private void BuildGroup(AlpsSequence sequence, AlpsNoteGroup group)
        {
            var span = AlpsSequenceEditing.GroupOf(sequence, group);
            if (span == null)
            {
                return;
            }

            var groupId = group.id;
            var card = Card("group", AlpsStrings.Tr("seq.group.name", sequence.groups.IndexOf(group) + 1),
                AlpsStrings.Tr("seq.insp.group.desc", span.members.Count));

            var length = new AlpsStepper(AlpsStrings.Tr("seq.insp.length"), AlpsStrings.Tr("unit.beats"), Grid)
            {
                name = "alps-seq-insp-group-length",
                Minimum = AlpsSequenceEditing.Rnd(span.reach),
                tooltip = AlpsStrings.Tr("seq.insp.group.length.tip"),
            };
            length.SetValueWithoutNotify(AlpsSequenceEditing.Rnd(span.span));
            length.RegisterValueChangedCallback(evt =>
            {
                if (!IsOwnChange(evt, length))
                {
                    return;
                }

                var value = evt.newValue;
                Change("Set ALPS Group Length", null, (s, _) =>
                {
                    AlpsSequenceEditing.SetGroupSpan(s, s.FindGroup(groupId), value);
                    State.CoverGroupOnCommit(groupId);
                });
            });
            card.Body.Add(length);

            var times = new AlpsStepper(AlpsStrings.Tr("seq.insp.repeat"), AlpsStrings.Tr("seq.insp.unit.times"), 1f)
            {
                name = "alps-seq-insp-group-repeat",
                Minimum = 1f,
                Maximum = 64f,
                tooltip = AlpsStrings.Tr("seq.insp.group.repeat.tip"),
            };
            times.SetValueWithoutNotify(AlpsSequenceEditing.Rnd(span.length / Mathf.Max(span.span, 1e-6f)));
            times.RegisterValueChangedCallback(evt =>
            {
                if (!IsOwnChange(evt, times))
                {
                    return;
                }

                var value = evt.newValue;
                Change("Repeat ALPS Group", null, (s, _) =>
                {
                    AlpsSequenceEditing.SetGroupTimes(s, s.FindGroup(groupId), value);
                    State.CoverGroupOnCommit(groupId);
                });
            });
            card.Body.Add(times);

            var ungroup = Row(string.Empty);
            ungroup.Add(TextButton(AlpsStrings.Tr("seq.insp.group.ungroup"), () => _view.Edit("Ungroup ALPS Notes", s => State.Ungroup(s, new[] { groupId }))));
            card.Body.Add(ungroup);
        }

        // --- Clip ---

        private void BuildClip(AlpsSequence sequence, List<AlpsNote> notes, Scope all, List<AlpsSequenceTrack> tracks)
        {
            var shown = notes[0];
            var description = tracks.Count == 1
                ? Path(_host.Document.TargetOf(tracks[0])) ?? AlpsStrings.Tr("seq.insp.clip.noTarget")
                : AlpsStrings.Tr("seq.insp.clip.tracks", tracks.Count);
            var card = Card("clip", AlpsStrings.Tr("seq.insp.clip.title"), description);
            CardAction(card, Duplicate, AlpsStrings.Tr("seq.menu.duplicate"), () => _view.DuplicateSelection());
            CardAction(card, AlpsIcons.Copy, AlpsStrings.Tr("seq.insp.clip.copy"), () => _view.CopySelection());
            CardAction(card, AlpsIcons.Trash, AlpsStrings.Tr("seq.menu.delete"), () => _view.DeleteSelection(), true);
            var body = card.Body;
            var grid = Grid;
            var beats = AlpsStrings.Tr("unit.beats");
            var minBeat = AlpsSequenceEditing.MinBeat(sequence);

            // The start counts beats from 1, as the ruler does; the notes move together. A note
            // the first beat or a tempo change left before the start keeps its place: the field
            // shows it, and a note goes no further back than the start or where it is.
            var low = notes.Min(note => note.start);
            var start = new AlpsStepper(AlpsStrings.Tr("seq.insp.start"), AlpsStrings.Tr("seq.insp.unit.beatNumber"), grid)
            {
                name = "alps-seq-insp-start",
                Minimum = AlpsSequenceEditing.Rnd(Math.Min(minBeat, low) + 1f),
            };
            start.SetValueWithoutNotify(AlpsSequenceEditing.Rnd(low + 1f));
            start.RegisterValueChangedCallback(evt =>
            {
                if (!IsOwnChange(evt, start))
                {
                    return;
                }

                var value = evt.newValue;
                Change("Move ALPS Notes", all, (s, targets) =>
                {
                    var min = AlpsSequenceEditing.MinBeat(s);
                    var delta = value - 1f - targets.Min(note => note.start);
                    foreach (var note in targets)
                    {
                        note.start = AlpsSequenceEditing.Rnd(Math.Max(Math.Min(min, note.start), note.start + delta));
                    }

                    foreach (var whole in AlpsSequencerState.WholeGroups(s, all.ids))
                    {
                        whole.start = AlpsSequenceEditing.Rnd(Math.Max(Math.Min(min, whole.start), whole.start + delta));
                        State.CoverGroupOnCommit(whole.id);
                    }
                }, ChangeFlags.Resolve);
            });
            body.Add(start);

            // A note that repeats is the note itself and copies of it: its length is the note's own.
            var anyRepeats = notes.Any(note => note.Repeats);
            var repeatMixed = notes.Any(note => note.Repeats != shown.Repeats || Mathf.Abs(note.repeat - shown.repeat) > 1e-6f);
            var repeats = shown.Repeats && !repeatMixed;
            if (anyRepeats)
            {
                // Each note is held to its own longest (a repeating note to HitMax intervals) when
                // it is written, so the field takes as much as the longest of them allows.
                var longest = notes.Max(note => note.Repeats ? Mathf.Max(note.repeat, AlpsSequenceEditing.MinLength) * AlpsNote.HitMax : float.MaxValue);
                var length = new AlpsStepper(AlpsStrings.Tr("seq.insp.length"), beats, grid)
                {
                    name = "alps-seq-insp-length",
                    Minimum = AlpsSequenceEditing.MinLength,
                    Maximum = longest < float.MaxValue ? AlpsSequenceEditing.Rnd(longest) : float.MaxValue,
                    tooltip = AlpsStrings.Tr("seq.insp.length.tip"),
                };
                length.SetValueWithoutNotify(AlpsSequenceEditing.Rnd(shown.HitLength));
                length.showMixedValue = notes.Any(note => Mathf.Abs(note.HitLength - shown.HitLength) > 1e-6f);
                length.RegisterValueChangedCallback(evt =>
                {
                    if (!IsOwnChange(evt, length))
                    {
                        return;
                    }

                    var value = evt.newValue;
                    Change("Set ALPS Note Length", all, (s, targets) => targets.ForEach(note => SetNoteLength(note, value)), ChangeFlags.Resolve);
                });
                StepEachOnItsOwn(length, all, "Set ALPS Note Length", note => note.HitLength, SetNoteLength);
                body.Add(length);
            }
            else
            {
                var length = Stepper(AlpsStrings.Tr("seq.insp.length"), beats, grid, AlpsSequenceEditing.MinLength, float.MaxValue, all,
                    "Set ALPS Note Length", note => note.length, (note, value) => note.length = AlpsSequenceEditing.Rnd(value), ChangeFlags.Resolve);
                length.name = "alps-seq-insp-length";
                StepEachOnItsOwn(length, all, "Set ALPS Note Length", note => note.length, SetNoteLength);
                body.Add(length);
            }

            // The fades; the out only where a note fades out, and each kept off the other.
            var fades = Row(AlpsStrings.Tr("seq.insp.fade"));
            fades.name = "alps-seq-insp-fades";
            fades.Add(Unit(AlpsStrings.Tr("seq.insp.fade.in")));
            var fadeIn = Number(beats, "0.####", 0f, 64f, all, "Set ALPS Note Fade", note => note.fadeIn,
                (note, value) => note.fadeIn = value, ChangeFlags.Resolve,
                (s, targets) => targets.ForEach(note => AlpsSequenceEditing.KeepFades(note, true)));
            fadeIn.name = "alps-seq-insp-fade-in";
            fades.Add(fadeIn);
            if (notes.Any(note => note.UsesFadeOut))
            {
                fades.Add(Unit(AlpsStrings.Tr("seq.insp.fade.out")));
                var fadeOut = Number(beats, "0.####", 0f, 64f, all, "Set ALPS Note Fade", note => note.fadeOut,
                    (note, value) => note.fadeOut = value, ChangeFlags.Resolve,
                    (s, targets) => targets.ForEach(note => AlpsSequenceEditing.KeepFades(note, false)));
                fadeOut.name = "alps-seq-insp-fade-out";
                fades.Add(fadeOut);
            }

            body.Add(fades);

            if (notes.Any(HasFade))
            {
                var shape = Segments(AlpsStrings.Tr("seq.insp.shape"), new[] { AlpsStrings.Tr("seq.insp.shape.sine"), AlpsStrings.Tr("seq.insp.shape.push") },
                    all, "Set ALPS Fade Shape", note => (int)note.shape, (note, value) => note.shape = (AlpsFadeShape)value, ChangeFlags.Resolve);
                shape.tooltip = AlpsStrings.Tr("seq.insp.shape.tip");
                shape.name = "alps-seq-insp-shape";
                body.Add(shape);
            }

            var lag = Stepper(AlpsStrings.Tr("seq.insp.lag"), beats, 0.05f, 0f, 16f, all, "Set ALPS Note Lag",
                note => note.lag, (note, value) => note.lag = AlpsSequenceEditing.Rnd(value), ChangeFlags.Resolve);
            lag.tooltip = AlpsStrings.Tr("seq.insp.lag.tip");
            lag.name = "alps-seq-insp-lag";
            body.Add(lag);

            // How many times the note plays, itself included.
            var times = new AlpsStepper(AlpsStrings.Tr("seq.insp.repeat"), AlpsStrings.Tr("seq.insp.unit.times"), 1f)
            {
                name = "alps-seq-insp-repeat",
                Minimum = 1f,
                Maximum = 64f,
                tooltip = AlpsStrings.Tr("seq.insp.repeat.tip"),
            };
            times.SetValueWithoutNotify(Mathf.Round(shown.Times * 1000f) / 1000f);
            times.showMixedValue = notes.Any(note => Mathf.Abs(note.Times - shown.Times) > 1e-6f);
            times.RegisterValueChangedCallback(evt =>
            {
                if (!IsOwnChange(evt, times))
                {
                    return;
                }

                var value = evt.newValue;
                Change("Repeat ALPS Notes", all, (s, targets) => targets.ForEach(note => AlpsSequenceEditing.SetTimes(note, value)), ChangeFlags.Resolve);
            });
            body.Add(times);

            if (repeats)
            {
                // The interval shows the gap from the end of the note to its next copy: below 0
                // they overlap. Each note keeps to its own limits, so the field reaches as far as
                // the loosest of them.
                var gap = new AlpsStepper(AlpsStrings.Tr("seq.insp.gap"), beats, grid)
                {
                    name = "alps-seq-insp-gap",
                    Minimum = AlpsSequenceEditing.Rnd(notes.Min(LeastGap)),
                    Maximum = AlpsSequenceEditing.Rnd(notes.Max(MostGap)),
                    tooltip = AlpsStrings.Tr("seq.insp.gap.tip"),
                };
                gap.SetValueWithoutNotify(AlpsSequenceEditing.Rnd(Gap(shown)));
                gap.showMixedValue = notes.Any(note => Mathf.Abs(Gap(note) - Gap(shown)) > 1e-6f);
                gap.RegisterValueChangedCallback(evt =>
                {
                    if (!IsOwnChange(evt, gap))
                    {
                        return;
                    }

                    var value = evt.newValue;
                    Change("Set ALPS Note Interval", all, (s, targets) => targets.ForEach(note => SetGap(note, value)), ChangeFlags.Resolve);
                });
                StepEachOnItsOwn(gap, all, "Set ALPS Note Interval", Gap, SetGap);
                body.Add(gap);

                var speed = Row(AlpsStrings.Tr("seq.insp.speed"), AlpsStrings.Tr("seq.insp.speed.tip"));
                speed.name = "alps-seq-insp-speed";
                speed.Add(TextButton(AlpsStrings.Tr("seq.insp.speed.faster"), () => _view.Edit("Speed ALPS Notes", s => State.SpeedSelection(s, 0.5))));
                speed.Add(TextButton(AlpsStrings.Tr("seq.insp.speed.slower"), () => _view.Edit("Speed ALPS Notes", s => State.SpeedSelection(s, 2.0))));
                body.Add(speed);
            }
        }

        /// <summary>The length the Length field writes: a repeating note's own (its hits), anything else's whole length.</summary>
        private static void SetNoteLength(AlpsNote note, float value)
        {
            if (note.Repeats)
            {
                AlpsSequenceEditing.SetHitLength(note, value);
            }
            else
            {
                note.length = AlpsSequenceEditing.Rnd(Math.Max(AlpsSequenceEditing.MinLength, value));
            }
        }

        /// <summary>The gap between the end of a repeating note and its next copy.</summary>
        private static float Gap(AlpsNote note)
        {
            return note.repeat - note.HitLength;
        }

        /// <summary>The smallest gap a repeating note takes without its own length changing: its copies as close as HitMax of them on one hit.</summary>
        private static float LeastGap(AlpsNote note)
        {
            var hitLength = note.HitLength;
            return Mathf.Max(AlpsSequenceEditing.MinLength, hitLength / AlpsNote.HitMax) - hitLength;
        }

        private static float MostGap(AlpsNote note)
        {
            return AlpsSequenceEditing.MaxSpacing - note.HitLength;
        }

        /// <summary>Sets the gap of a repeating note within its own limits, so its length stays as it is.</summary>
        private static void SetGap(AlpsNote note, float value)
        {
            if (!note.Repeats)
            {
                return;
            }

            var gap = Mathf.Clamp(value, LeastGap(note), MostGap(note));
            AlpsSequenceEditing.SetSpacing(note, gap + note.HitLength);
        }

        /// <summary>
        /// While the notes behind <paramref name="field"/> differ, its - and + step each of them by
        /// one step from its own value, so no note changes by more than the step pressed. Typed
        /// values still go to every note as they are.
        /// </summary>
        private void StepEachOnItsOwn(AlpsStepper field, Scope scope, string undoName, Func<AlpsNote, float> get, Action<AlpsNote, float> set)
        {
            if (!field.showMixedValue)
            {
                return;
            }

            field.StepOverride = direction =>
            {
                var step = field.Step;
                Change(undoName, scope, (s, targets) =>
                {
                    foreach (var note in targets)
                    {
                        var value = get(note);
                        var next = direction > 0
                            ? AlpsStepper.StepUp(value, step, field.Subdivides)
                            : AlpsStepper.StepDown(value, step, field.Subdivides);
                        set(note, AlpsSequenceEditing.Rnd(Mathf.Max(field.Minimum, next)));
                    }
                }, ChangeFlags.Resolve);
            };
        }

        // --- Order ---

        private void BuildOrder(Scope all)
        {
            var card = Card("order", AlpsStrings.Tr("seq.insp.order.title"), AlpsStrings.Tr("seq.insp.order.desc"));
            var order = Segments(AlpsStrings.Tr("common.order"), new[] { AlpsStrings.Tr("common.order.normal"), AlpsStrings.Tr("common.order.reverse") },
                all, "Set ALPS Note Order", note => note.order == AlpsOrderMode.Reverse ? 1 : 0,
                (note, value) => note.order = value == 1 ? AlpsOrderMode.Reverse : AlpsOrderMode.Normal);
            order.name = "alps-seq-insp-order";
            card.Body.Add(order);
            var symmetric = Toggle(AlpsStrings.Tr("common.symmetric"), all, "Set ALPS Note Symmetric", note => note.symmetric, (note, value) => note.symmetric = value);
            symmetric.name = "alps-seq-insp-symmetric";
            card.Body.Add(symmetric);
            var size = Stepper(AlpsStrings.Tr("seq.insp.order.unit"), AlpsStrings.Tr("unit.light"), 1f, 1f, 16f, all, "Set ALPS Note Fixture Group",
                note => note.fixtureGroupSize, (note, value) => note.fixtureGroupSize = Mathf.Max(1, Mathf.RoundToInt(value)));
            size.name = "alps-seq-insp-group-size";
            card.Body.Add(size);
        }
    }
}
