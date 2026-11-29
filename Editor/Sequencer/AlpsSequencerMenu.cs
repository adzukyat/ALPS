using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// A context menu of the ALPS timeline: the items of a <see cref="GenericMenu"/>, gathered
    /// first so a test can read them and pick one (<see cref="Intercept"/>), since a menu the
    /// editor shows cannot be driven by events.
    /// </summary>
    public sealed class AlpsSequencerMenu
    {
        /// <summary>One line of the menu: an item, a disabled item, or a separator (no text).</summary>
        public sealed class Item
        {
            public string text;
            public bool enabled;
            public bool on;
            public Action action;

            public bool IsSeparator => string.IsNullOrEmpty(text);
        }

        /// <summary>When set, a menu that would be shown is handed here instead. Tests set it.</summary>
        internal static Action<AlpsSequencerMenu> Intercept;

        private readonly List<Item> _items = new List<Item>();

        public IReadOnlyList<Item> Items => _items;

        public int GetItemCount()
        {
            return _items.Count;
        }

        public void AddItem(string text, bool on, Action action)
        {
            _items.Add(new Item { text = text, enabled = true, on = on, action = action });
        }

        public void AddItem(GUIContent content, bool on, GenericMenu.MenuFunction action)
        {
            AddItem(content.text, on, () => action());
        }

        public void AddDisabledItem(string text)
        {
            _items.Add(new Item { text = text, enabled = false });
        }

        public void AddDisabledItem(GUIContent content)
        {
            AddDisabledItem(content.text);
        }

        public void AddSeparator(string path)
        {
            _items.Add(new Item { text = null });
        }

        /// <summary>The enabled item called <paramref name="text"/>, or null.</summary>
        public Item Find(string text)
        {
            foreach (var item in _items)
            {
                if (item.enabled && item.text == text)
                {
                    return item;
                }
            }

            return null;
        }

        public void ShowAsContext()
        {
            if (Intercept != null)
            {
                Intercept(this);
                return;
            }

            Build().ShowAsContext();
        }

        public void DropDown(Rect anchor)
        {
            if (Intercept != null)
            {
                Intercept(this);
                return;
            }

            Build().DropDown(anchor);
        }

        private GenericMenu Build()
        {
            var menu = new GenericMenu();
            foreach (var item in _items)
            {
                if (item.IsSeparator)
                {
                    menu.AddSeparator(string.Empty);
                }
                else if (!item.enabled)
                {
                    menu.AddDisabledItem(new GUIContent(item.text));
                }
                else
                {
                    var action = item.action;
                    menu.AddItem(new GUIContent(item.text), item.on, () => action?.Invoke());
                }
            }

            return menu;
        }
    }
}
