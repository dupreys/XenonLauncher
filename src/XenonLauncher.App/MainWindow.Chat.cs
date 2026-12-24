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
            XboxMode.Note($"Chat: abrindo a conversa com {friendName}; janelas da Steam antes: {ChatWindows.Describe(before)}");

            // the Steam client may need a few seconds (or to start) before the window exists
            var chat = IntPtr.Zero;
            for (var attempt = 0; attempt < 40 && chat == IntPtr.Zero; attempt++)
            {
                await Task.Delay(300);
                chat = await Task.Run(() => ChatWindows.FindChat(before, friendName));
                // Steam may open the chat in a window that has no friend name in its title: after a few seconds the Steam window in front is taken
                if (chat == IntPtr.Zero && attempt >= 8)
                {
                    var front = await Task.Run(() => { var w = ChatWindows.ForegroundSteam(out var t); return (w, t); });
                    if (front.w != IntPtr.Zero && !front.t.Equals("Steam", StringComparison.OrdinalIgnoreCase)) chat = front.w;
                }
                if (attempt is 0 or 10 or 25) XboxMode.Note($"Chat: tentativa {attempt + 1}, janelas da Steam agora: {ChatWindows.Describe(await Task.Run(ChatWindows.SteamWindows))}");
            }
            if (chat == IntPtr.Zero)
            {
                XboxMode.Note("Chat: a janela da conversa não foi encontrada.");
                Say("Não achei a janela do chat na Steam. A conversa pode ter aberto no cliente da Steam.");
                return;
            }
            XboxMode.Note("Chat: janela encontrada.");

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
