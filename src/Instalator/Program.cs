// Instalator spolszczenia Werewolf: The Apocalypse - Heart of the Forest.
// PlayerInstaller.cs: wykrywanie gry, kontrole, kopie, wycofanie, deinstalacja.
// WerewolfPatcher.cs: wgrywanie tekstu (uruchamiany jako proces potomny).
using System.Text;

const string Polecenie = "setup-werewolf-pl";

if (Environment.GetEnvironmentVariable(PlayerInstaller.EngineEnvVar) == "1" || (args.Length > 0 && args[0] == Polecenie))
{
    InstallerSession.SuppressPause = true;
    try { Console.OutputEncoding = Encoding.UTF8; } catch { }
    if (args.Length > 0 && args[0] == Polecenie)
        return WerewolfPatcher.Setup(args.Skip(1).ToArray());
    Console.Error.WriteLine("Nieznane polecenie silnika.");
    return 1;
}

return PlayerInstaller.Run(args, (game, root) => WerewolfPatcher.Setup(new[] { root }));
