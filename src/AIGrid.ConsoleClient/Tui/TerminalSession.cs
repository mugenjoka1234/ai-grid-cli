namespace AIGrid.ConsoleClient.Tui;

/// <summary>
/// Terminal citizenship (CLI best-practices audit #1): the TUI runs on the ALTERNATE
/// screen buffer, so the player's scrollback survives the game and quitting restores the
/// terminal exactly — the vim/htop convention. Exit must be reachable from every path:
/// normal end, quit, Ctrl-C, and crash (finally + CancelKeyPress both call it; it is
/// idempotent by construction — the sequences are harmless to repeat).
/// </summary>
public static class TerminalSession
{
    public static void Enter(TextWriter w)
    {
        w.Write("\x1b[?1049h"); // switch to the alternate buffer
        w.Flush();
    }

    public static void Exit(TextWriter w)
    {
        w.Write("\x1b[?25h");   // cursor back on (prompts may have hidden it)
        w.Write("\x1b[?1049l"); // back to the main buffer, scrollback intact
        w.Flush();
    }
}
