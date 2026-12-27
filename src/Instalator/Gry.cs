// Jedyna gra obslugiwana przez ten instalator.
static class Gry
{
    public static readonly GameDef Werewolf = new(
        "werewolf",
        "Werewolf: The Apocalypse - Heart of the Forest",
        "Heart of the Forest_Data",
        "Heart of the Forest.exe",
        "1342620",
        new[] { "Werewolf The Apocalypse - Heart of the Forest", "Werewolf The Apocalypse Heart of the Forest", "Heart of the Forest" },
        new[] { "Heart of the Forest" },
        "werewolf",
        new[]
        {
            @"Heart of the Forest_Data\resources.assets",
            @"Heart of the Forest_Data\level1",
            @"Heart of the Forest_Data\level2",
            @"Heart of the Forest_Data\sharedassets2.assets",
            @"Heart of the Forest_Data\Managed\Assembly-CSharp.dll",
            @"Heart of the Forest_Data\sharedassets0.assets",
            @"Heart of the Forest_Data\StreamingAssets\Bundles\scenes_wod01_0-prologue.hd",
            @"Heart of the Forest_Data\StreamingAssets\Bundles\scenes_wod01_1-day1.hd",
            @"Heart of the Forest_Data\StreamingAssets\Bundles\scenes_wod01_2-day2.hd",
            @"Heart of the Forest_Data\StreamingAssets\Bundles\scenes_wod01_3-night2.hd",
            @"Heart of the Forest_Data\StreamingAssets\Bundles\scenes_wod01_4-day3.hd",
            @"Heart of the Forest_Data\StreamingAssets\Bundles\scenes_wod01_5-day4.hd",
            @"Heart of the Forest_Data\StreamingAssets\Bundles\scenes_wod01_6-day5.hd",
        },
        Array.Empty<string>())
    {
        EngineCommand = "setup-werewolf-pl",
        AfterInstallHint = "Uruchom gre - teksty sa juz po polsku.",
        // Gra nie ma wyboru jezyka - polski zastepuje angielski, wiec wystarczy,
        // ze skrypt dialogow faktycznie sie zmienil.
        Verify = root =>
        {
            var res = Path.Combine(root, "Heart of the Forest_Data", "resources.assets");
            var bak = res + PlayerInstaller.BackupSuffix;
            return File.Exists(bak) && PlayerInstaller.Sha256(res) != PlayerInstaller.Sha256(bak)
                ? null : "skrypt dialogow (resources.assets) nie zostal zmieniony";
        },
    };

    public static readonly GameDef[] Wszystkie = { Werewolf };
}
