using Avalonia.Controls;
using Avalonia.Threading;

namespace ElementIV.App.Views;

/// <summary>Lists that drop down from a button to pick one thing from: the EQ profiles.</summary>
internal static class Pickers
{
    /// <summary>
    /// Closes the list a button opened, once the click on one of its rows has done its work.
    /// Closing it in the click itself takes the row out of the window half way through, and with
    /// it the command the click was about to run: the list closed and nothing had been picked.
    /// </summary>
    public static void CloseAfterClick(Button opener) => Dispatcher.UIThread.Post(() => opener.Flyout?.Hide());
}
