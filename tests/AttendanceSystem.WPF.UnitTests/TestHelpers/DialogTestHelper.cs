using System.Reflection;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.TestHelpers;

internal static class DialogTestHelper
{
    /// <summary>
    /// Attaches a capture callback to a Prism 9 IDialogAware ViewModel's RequestClose listener.
    /// </summary>
    public static Func<IDialogResult?> AttachCloseListener(IDialogAware viewModel)
    {
        IDialogResult? captured = null;
        var listener = CreateListener(r => captured = r);

        var field = viewModel.GetType().GetField(
            "<RequestClose>k__BackingField",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (field != null)
        {
            field.SetValue(viewModel, listener);
        }

        return () => captured;
    }

    private static DialogCloseListener CreateListener(Action<IDialogResult> callback)
    {
        var ctor = typeof(DialogCloseListener).GetConstructor(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null,
            new[] { typeof(Action<IDialogResult>) },
            null);

        return ctor != null
            ? (DialogCloseListener)ctor.Invoke(new object[] { callback })
            : default;
    }
}
