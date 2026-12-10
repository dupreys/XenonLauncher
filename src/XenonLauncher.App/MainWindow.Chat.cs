using System.Diagnostics;

namespace XenonLauncher.App;

// The chat with a friend is the Steam client's own window. The launcher opens it, makes it fill the screen and gives it its keyboard
// (ChatKeyboard) that types into it. The launcher never signs in to Steam and never sends anything by itself.
public partial class MainWindow
{
    private ChatKeyboard? _chatKeyboard;
    private bool _chatOpening;

    private async Task OpenFriendChatAsync(string url, string friendName)
    {
        if (_chatOpening || _chatKeyboard is not null) return;
        _chatOpening = true;
        try
        {
            var before = await Task.Run(ChatWindows.SteamWindows);
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { Say("Não consegui abrir a Steam."); return; }
            Say("Abrindo a conversa…");

            // the Steam client may need a few seconds (or to start) before the window exists
            var chat = IntPtr.Zero;
            for (var attempt = 0; attempt < 40 && chat == IntPtr.Zero; attempt++)
            {
                await Task.Delay(300);
                chat = await Task.Run(() => ChatWindows.FindChat(before, friendName));
            }
            if (chat == IntPtr.Zero) return; // the chat opened (or not) in Steam; there is nothing to steer

            WindowFront.BringToFront(chat);
            var keyboard = new ChatKeyboard(chat, () => { _chatKeyboard = null; BackgroundPad.SetActive(_runs.Count > 0 || XboxMode.Active); BringLauncherToFront(); });
            _chatKeyboard = keyboard;
            BackgroundPad.SetActive(true); // the Steam chat is in front: XInput hears nothing, so the controller is read in the background
            keyboard.Start();
        }
        catch (Exception) { _chatKeyboard = null; }
        finally { _chatOpening = false; }
    }
}
