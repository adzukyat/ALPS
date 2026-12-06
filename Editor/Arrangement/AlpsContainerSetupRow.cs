using UnityEngine.UIElements;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// The step after adding fixtures, at the foot of the container inspector. A top
    /// container holding fixtures that nothing plays yet offers to set up a show around it
    /// (<see cref="AlpsTimelineSetup"/>), one a show already drives offers to open it in the
    /// ALPS Timeline, one only old lighting tracks drive offers to convert them, and any
    /// other container shows nothing here.
    /// </summary>
    public class AlpsContainerSetupRow : VisualElement
    {
        private readonly AlpsContainer _container;
        private readonly VisualElement _button;
        private readonly Label _title;

        public AlpsContainerSetupRow(AlpsContainer container)
        {
            _container = container;
            AddToClassList("alps-setup");

            _button = new VisualElement();
            _button.AddToClassList("alps-add__button");
            _title = new Label();
            _title.AddToClassList("alps-add__title");
            _button.Add(_title);
            _button.RegisterCallback<PointerDownEvent>(_ => Run());
            Add(_button);

            Refresh();
        }

        /// <summary>What the button does now.</summary>
        public AlpsContainerSetupStep Step { get; private set; }

        /// <summary>The button's caption, for tests.</summary>
        public string Title => _title.text;

        public void Refresh()
        {
            if (_container == null)
            {
                Step = AlpsContainerSetupStep.None;
            }
            else if (AlpsTimelineSetup.FindDirector(_container) != null)
            {
                Step = AlpsContainerSetupStep.Open;
            }
            else if (AlpsTimelineSetup.FindOldDirector(_container) != null)
            {
                Step = AlpsContainerSetupStep.Convert;
            }
            else
            {
                Step = AlpsTimelineSetup.CanSetUp(_container) ? AlpsContainerSetupStep.SetUp : AlpsContainerSetupStep.None;
            }

            style.display = Step == AlpsContainerSetupStep.None ? DisplayStyle.None : DisplayStyle.Flex;
            var key = Step == AlpsContainerSetupStep.Open ? "setup.openTimeline"
                : Step == AlpsContainerSetupStep.Convert ? "setup.convert"
                : "setup.timeline";
            _title.text = AlpsStrings.Tr(key);
            _button.tooltip = AlpsStrings.Tr(key + ".tip");
        }

        private void Run()
        {
            Refresh();
            switch (Step)
            {
                case AlpsContainerSetupStep.SetUp:
                    AlpsTimelineSetup.Open(AlpsTimelineSetup.SetUp(_container));
                    break;
                case AlpsContainerSetupStep.Open:
                    AlpsTimelineSetup.Open(AlpsTimelineSetup.FindDirector(_container));
                    break;
                case AlpsContainerSetupStep.Convert:
                    AlpsShowConverter.RunInteractive(AlpsTimelineSetup.FindOldDirector(_container));
                    break;
            }

            Refresh();
        }
    }

    public enum AlpsContainerSetupStep
    {
        None,
        SetUp,
        Open,
        Convert,
    }
}
