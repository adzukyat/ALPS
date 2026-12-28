using AdzukiSoft.ALPS.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// The cards of an ALPS Timeline window's selection, as Unity's Inspector shows them: the
    /// selection object's own editor, its UI in a window of its own inside the padding and the
    /// scroll view Unity's inspector element gives a component, so tests send pointer events to
    /// it and read its layout. One host is one Inspector; several are several.
    /// </summary>
    public sealed class AlpsCardsHost : EditorWindow
    {
        /// <summary>What Unity's inspector element pads an editor's UI with, left and right.</summary>
        public const float PadLeft = 15f;
        public const float PadRight = 6f;

        private UnityEditor.Editor _editor;

        /// <summary>The editor of the window's selection object this host shows.</summary>
        public AlpsSequencerSelectionEditor Editor => _editor as AlpsSequencerSelectionEditor;

        /// <summary>The cards the editor built.</summary>
        public AlpsSequencerInspector Cards => Editor != null ? Editor.Cards : null;

        public static AlpsCardsHost Open(AlpsSequencerWindow window, float width = 497f, float height = 1150f)
        {
            // Placed and sized as asked, at the top left where the windows of the other tests are.
            var host = CreateInstance<AlpsCardsHost>();
            host.titleContent = new GUIContent("Cards");
            host.minSize = new Vector2(width, height);
            host.maxSize = new Vector2(width, height);
            host.ShowUtility();
            host.position = new Rect(0f, 0f, width, height);
            host.Build(window);
            return host;
        }

        private void Build(AlpsSequencerWindow window)
        {
            _editor = UnityEditor.Editor.CreateEditor(window.SelectionObject);
            Assert(_editor is AlpsSequencerSelectionEditor, "The selection object has the cards' editor.");
            var scroll = new ScrollView(ScrollViewMode.Vertical)
            {
                name = "alps-test-inspector-scroll",
                verticalScrollerVisibility = ScrollerVisibility.Hidden,
                horizontalScrollerVisibility = ScrollerVisibility.Hidden,
            };
            scroll.style.flexGrow = 1f;
            var element = new VisualElement { name = "alps-test-inspector-element" };
            element.style.paddingLeft = PadLeft;
            element.style.paddingRight = PadRight;
            element.Add(_editor.CreateInspectorGUI());
            scroll.Add(element);
            rootVisualElement.Add(scroll);
        }

        private static void Assert(bool condition, string message)
        {
            NUnit.Framework.Assert.IsTrue(condition, message);
        }

        /// <summary>A new Inspector window of Unity's own, as the harnesses that run with a window show the cards in.</summary>
        public static EditorWindow OpenInspector(Rect position)
        {
            var type = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.InspectorWindow");
            var inspector = (EditorWindow)CreateInstance(type);
            inspector.Show();
            inspector.position = position;
            return inspector;
        }

        /// <summary>The cards <paramref name="inspector"/> shows now, or null.</summary>
        public static AlpsSequencerInspector CardsIn(EditorWindow inspector)
        {
            return inspector != null ? inspector.rootVisualElement.Q<AlpsSequencerInspector>() : null;
        }

        /// <summary>The element named <paramref name="name"/> on the cards, or null.</summary>
        public T Q<T>(string name) where T : VisualElement
        {
            return rootVisualElement.Q<T>(name);
        }

        public void Send(EventBase evt)
        {
            rootVisualElement.panel.visualTree.SendEvent(evt);
        }

        private void OnDestroy()
        {
            rootVisualElement.Clear();
            if (_editor != null)
            {
                DestroyImmediate(_editor);
            }
        }
    }
}
