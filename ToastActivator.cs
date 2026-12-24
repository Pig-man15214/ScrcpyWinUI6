using System.Runtime.InteropServices;
using CommunityToolkit.WinUI.Notifications;

namespace ScrcpyWinUI;

/// <summary>
/// COM activator for toast notifications in an unpackaged app.
/// Required by DesktopNotificationManagerCompat.RegisterActivator.
/// </summary>
[ClassInterface(ClassInterfaceType.None)]
[ComSourceInterfaces(typeof(INotificationActivationCallback))]
[ComVisible(true)]
[Guid("A1B2C3D4-E5F6-4A7B-8C9D-0E1F2A3B4C5D")]
public sealed class ToastActivator : NotificationActivator
{
    public override void OnActivated(string arguments, NotificationUserInput userInput, string appUserModelId)
    {
        // Clicking the toast just brings the app back; no special action needed.
    }
}
