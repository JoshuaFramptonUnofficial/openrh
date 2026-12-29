using System.Diagnostics;
using OpenRH.API.Diagnostics;
using OpenRH.Core.StartWindow;

// Shows the "please wait" window of the start without the game, on a made-up game folder.
//   demo               the whole course on the screen, about 30 seconds
//   pictures <folder>  the same course on a desktop nobody sees, with a PNG of each state

var hidden = args.Length == 2 && args[0] == "pictures";
if (!hidden && args is not ["demo"])
{
    Console.Error.WriteLine("Usage: OpenRH.WaitWindow demo | pictures <folder>");
    return 2;
}

using var game = new MadeUpGame();
if (hidden)
{
    Directory.CreateDirectory(args[1]);
    HiddenDesktop.Enter();
}

var clock = Stopwatch.StartNew();
game.UpdateCode();
var watcher = Begin();
Report("begun, after a game update");
Thread.Sleep(hidden ? 1_000 : 5_000);
Picture("0-getting-ready");
game.FinishRebuild();
watcher.ModsBegin();
Thread.Sleep(hidden ? 300 : 5_000);
Picture("1-loading");
game.UnpackTo(0);
for (var step = 1; step <= 43; step++)
{
    game.UnpackTo(step / 100.0);
    Thread.Sleep(hidden ? 5 : 100);
}

Picture("2-unpacking");
for (var step = 44; step <= 100; step++)
{
    game.UnpackTo(step / 100.0);
    Thread.Sleep(hidden ? 5 : 100);
}

game.FinishUnpacking();
Picture("3-loading-after-unpacking");
Thread.Sleep(hidden ? 0 : 5_000);

watcher.Frame();
watcher.SceneLoaded();
watcher.Frame();
Thread.Sleep(300);
Expect(watcher.IsOver, false, "still open during the first frame");
watcher.Frame();
var closing = Stopwatch.StartNew();
while (hidden && IsOpen() && closing.ElapsedMilliseconds < 5_000)
{
    Thread.Sleep(5);
}

Report($"closed {closing.ElapsedMilliseconds} ms after the first frame");
Expect(watcher.IsOver, true, "over after the first frame");
if (hidden)
{
    Expect(IsOpen(), false, "window gone");
    Direct("4-size-unknown", WaitText.For(new UnpackProgress(1_330_000_000, null)), 96);
    Direct("5-large-100", WaitText.For(new UnpackProgress(1_330_000_000, 3_085_687_308)), 96);
    Direct("6-large-150", WaitText.For(new UnpackProgress(1_330_000_000, 3_085_687_308)), 144);
    Direct("7-large-200", WaitText.For(new UnpackProgress(1_330_000_000, 3_085_687_308)), 192);
}

if (hidden)
{
    watcher = Begin();
    Report("begun, a start like any other");
    Thread.Sleep(1_500);
    Expect(IsOpen(), false, "no window before 2 s");
    Thread.Sleep(1_500);
    Expect(IsOpen(), true, "window after 2 s, also before the mods' turn");
    watcher.Stop();
    Thread.Sleep(800);
    Expect(IsOpen(), false, "window gone when the game closes");
}

Thread.Sleep(400); // the watcher's last line
return Environment.ExitCode;

StartWatcher Begin() =>
    StartWatcher.Begin(game.Root, game.Root, hasActiveMods: true, new ConsoleLogger(), hidden ? HiddenDesktop.Enter : null)!;

void Report(string text) => Console.WriteLine($"{clock.ElapsedMilliseconds,6} ms  {text}");

void Expect(bool actual, bool expected, string what)
{
    Report($"{(actual == expected ? "ok" : "WRONG")}: {what}");
    if (actual != expected)
    {
        Environment.ExitCode = 1;
    }
}

bool IsOpen() => HiddenDesktop.FindWaitWindow() != IntPtr.Zero;

void Picture(string name)
{
    if (!hidden)
    {
        return;
    }

    Thread.Sleep(700);
    var window = HiddenDesktop.FindWaitWindow();
    Expect(window != IntPtr.Zero, true, $"window open for {name}");
    if (window != IntPtr.Zero)
    {
        HiddenDesktop.Photograph(window, Path.Combine(args[1], name + ".png"));
    }
}

void Direct(string name, WaitText text, uint dpi)
{
    var over = false;
    var thread = new Thread(() =>
    {
        HiddenDesktop.Enter();
        new WaitWindow(() => text, () => 47_000, () => Volatile.Read(ref over), dpi).Run();
    });
    thread.Start();
    Picture(name);
    Volatile.Write(ref over, true);
    thread.Join();
}

internal sealed class ConsoleLogger : IRhLogger
{
    public void Info(string message) => Console.WriteLine($"           log: {message}");
    public void Warn(string message) => Console.WriteLine($"           log, warning: {message}");
    public void Error(string message) => Console.WriteLine($"           log, error: {message}");
    public void Debug(string message) { }
}
