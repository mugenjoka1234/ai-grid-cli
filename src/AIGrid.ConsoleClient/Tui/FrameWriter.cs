using Spectre.Console;
using Spectre.Console.Rendering;

namespace AIGrid.ConsoleClient.Tui;

/// <summary>
/// Flicker-free screen repaints (round-2 human feedback). AnsiConsole.Clear() blanks the
/// terminal and repaints from scratch — the blank frame in between reads as a full-page
/// flash every turn. Instead: home the cursor and overwrite the previous frame in place,
/// erasing each line's tail (ESC[K) and everything below the new frame (ESC[0J), so no
/// blank state is ever visible.
/// </summary>
public static class FrameWriter
{
    /// <summary>Wrap a rendered frame in the in-place-overwrite ANSI sequence. Pure.</summary>
    public static string Compose(string frame)
    {
        // ESC[K erases cursor→EOL; after \r (cursor back at column 0) it would wipe the
        // freshly painted line, so CRLF is normalized before the tail-erases go in.
        var body = frame.Replace("\r\n", "\n").Replace("\n", "\x1b[K\n");
        return "\x1b[H" + body + "\x1b[K\x1b[0J";
    }

    /// <summary>Render a frame off-screen with the live console's capabilities, then paint
    /// it over the previous frame in one write.</summary>
    public static void Paint(IRenderable frame)
    {
        var writer = new StringWriter();
        var offscreen = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.Yes,
            ColorSystem = (ColorSystemSupport)AnsiConsole.Profile.Capabilities.ColorSystem,
            Interactive = InteractionSupport.No,
            Out = new AnsiConsoleOutput(writer),
        });
        offscreen.Profile.Width = AnsiConsole.Profile.Width;
        offscreen.Profile.Height = AnsiConsole.Profile.Height;
        offscreen.Write(frame);
        AnsiConsole.Console.Profile.Out.Writer.Write(Compose(writer.ToString()));
        AnsiConsole.Console.Profile.Out.Writer.Flush();
    }
}
