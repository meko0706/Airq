using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AirQLive.ViewModels;

namespace AirQLive.Views;

public partial class AssistantView : System.Windows.Controls.UserControl
{
    public AssistantView() => InitializeComponent();

    private void AssistantContent_OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (Visibility != System.Windows.Visibility.Visible || AssistantContent is null || AssistantLayout is null) return;
        var rows = AssistantContent.RowDefinitions;
        // Wrapped source and status text must leave room for the scrollable conversation.
        var minimum = rows[0].ActualHeight + rows[1].ActualHeight + rows[3].ActualHeight + rows[2].MinHeight +
            AssistantContent.Margin.Top + AssistantContent.Margin.Bottom;
        minimum = Math.Max(570, minimum);
        if (Math.Abs(AssistantLayout.MinHeight - minimum) > 0.5) AssistantLayout.MinHeight = minimum;
    }

    private void QuestionInput_OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
        if (DataContext is not AssistantViewModel assistant || !assistant.SendCommand.CanExecute(null)) return;
        assistant.SendCommand.Execute(null);
        e.Handled = true;
    }

    private void ConversationScroll_OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentHeightChange <= 0 || DataContext is not AssistantViewModel { Messages.Count: > 0 }) return;
        if (e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - e.ExtentHeightChange - 80)
            ConversationScroll.ScrollToEnd();
    }
}
