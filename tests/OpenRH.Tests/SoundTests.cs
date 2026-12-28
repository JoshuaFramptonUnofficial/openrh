using System.Buffers.Binary;
using OpenRH.API.Assets;
using OpenRH.Overlay.Logic;
using OpenRH.Overlay.Logic.Audio;
using Xunit;

namespace OpenRH.Tests;

public sealed class SoundTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "openrh-sounds-" + Guid.NewGuid().ToString("N"));

    public SoundTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    private string Write(string relativePath, byte[] content)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return path;
    }

    private string Write(string relativePath, string text = "x") => Write(relativePath, System.Text.Encoding.UTF8.GetBytes(text));

    private static byte[] Wav(int format, int bits, byte[] data, int channels = 1, byte[]? extension = null, uint? dataSize = null)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(0);
        writer.Write("WAVE"u8);
        writer.Write("LIST"u8);
        writer.Write(3);
        writer.Write(new byte[4]);
        writer.Write("fmt "u8);
        writer.Write(16 + (extension?.Length ?? 0));
        writer.Write((ushort)format);
        writer.Write((ushort)channels);
        writer.Write(22050);
        writer.Write(22050 * channels * bits / 8);
        writer.Write((ushort)(channels * bits / 8));
        writer.Write((ushort)bits);
        writer.Write(extension ?? Array.Empty<byte>());
        writer.Write("data"u8);
        writer.Write(dataSize ?? (uint)data.Length);
        writer.Write(data);
        return stream.ToArray();
    }

    private static byte[] FloatBytes(params float[] values)
    {
        var bytes = new byte[values.Length * 4];
        for (var i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 4), values[i]);
        }

        return bytes;
    }

    [Theory]
    [InlineData(8, new byte[] { 128, 192, 0 })]
    [InlineData(16, new byte[] { 0, 0, 0, 0x40, 0, 0x80 })]
    [InlineData(24, new byte[] { 0, 0, 0, 0, 0, 0x40, 0, 0, 0x80 })]
    [InlineData(32, new byte[] { 0, 0, 0, 0, 0, 0, 0, 0x40, 0, 0, 0, 0x80 })]
    public void Wav_WholeNumberFormats_GiveTheSameSamples(int bits, byte[] data)
    {
        var expected = new[] { 0f, 0.5f, -1f };
        Assert.Equal(expected, WavPcmParser.Parse(Wav(1, bits, data)).Samples);

        // WAVE_FORMAT_EXTENSIBLE keeps the real format in the first two bytes of a GUID.
        var extension = new byte[24];
        extension[8] = 1;
        Assert.Equal(expected, WavPcmParser.Parse(Wav(0xFFFE, bits, data, extension: extension)).Samples);
    }

    [Fact]
    public void Wav_ReadsFloat_AndAStreamWithoutLength()
    {
        var data = FloatBytes(0.25f, -0.75f, 0.5f, 0f);
        var pcm = WavPcmParser.Parse(Wav(3, 32, data, channels: 2, dataSize: 0xFFFFFFFF));
        Assert.Equal((2, 22050, 2), (pcm.Channels, pcm.SampleRate, pcm.SampleFrames));
        Assert.Equal(new[] { 0.25f, -0.75f, 0.5f, 0f }, pcm.Samples);
    }

    [Theory]
    [InlineData("tone.ogg", 0.01)]
    [InlineData("tone.mp3", 0.03)]
    public void OggAndMp3_DecodeToTheTonesTheyWereMadeFrom(string file, double tolerance)
    {
        if (file.EndsWith("mp3") && !OperatingSystem.IsWindows())
        {
            return;
        }

        var pcm = AudioFile.Load(Fixture(file), 0f);
        Assert.Equal((2, 22050), (pcm.Channels, pcm.SampleRate));
        Assert.InRange(pcm.SampleFrames, 11025, 14000);
        Assert.InRange(Strength(pcm, 0, 440), 0.5 - tolerance, 0.5 + tolerance);
        Assert.InRange(Strength(pcm, 1, 880), 0.25 - tolerance, 0.25 + tolerance);
        Assert.InRange(Strength(pcm, 0, 880), 0, tolerance);
    }

    private static double Strength(WavPcmData pcm, int channel, double frequency)
    {
        const int Start = 3000;
        const int Count = 22050 / 4;
        double sine = 0, cosine = 0;
        for (var i = 0; i < Count; i++)
        {
            var angle = 2 * Math.PI * frequency * i / pcm.SampleRate;
            var value = pcm.Samples[((Start + i) * pcm.Channels) + channel];
            sine += value * Math.Sin(angle);
            cosine += value * Math.Cos(angle);
        }

        return 2 * Math.Sqrt((sine * sine) + (cosine * cosine)) / Count;
    }

    [Fact]
    public void BrokenFiles_OnlyEverGiveAReason()
    {
        var good = File.ReadAllBytes(Fixture("tone.ogg"));
        var random = new Random(5);
        for (var round = 0; round < 300; round++)
        {
            var bytes = good[..random.Next(40, good.Length)];
            for (var i = random.Next(12); i > 0; i--)
            {
                bytes[random.Next(4, bytes.Length)] = (byte)random.Next(256);
            }

            var path = Write("broken.ogg", bytes);
            var error = Record.Exception(() => AudioFile.Load(path, 0f));
            Assert.True(error is null or InvalidDataException, $"round {round}: {error}");
        }

        Assert.Throws<InvalidDataException>(() => AudioFile.Load(Write("text.mp3", "not a sound"), 0f));
        Assert.Throws<InvalidDataException>(() => AudioFile.Load(Write("empty.wav", Wav(1, 16, Array.Empty<byte>())), 0f));
        Assert.Throws<InvalidDataException>(() => AudioFile.Load(Write("adpcm.wav", Wav(2, 4, new byte[8])), 0f));
    }

    [Fact]
    public void ValuesThatAreNoSound_NeverReachTheGame()
    {
        var path = Write("odd.wav", Wav(3, 32, FloatBytes(float.NaN, float.PositiveInfinity, float.NegativeInfinity, -1e30f, 0.5f)));
        Assert.Equal(new[] { 0f, 1f, -1f, -1f, 0.5f }, AudioFile.Load(path, 0f).Samples);
    }

    [Fact]
    public void Ogg_WithAFalseLength_ReservesNoMoreThanItsPacketsFill()
    {
        var bytes = File.ReadAllBytes(Fixture("tone.ogg"));
        var lastPage = bytes.AsSpan().LastIndexOf("OggS"u8);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(lastPage + 6), 590L * 22050);
        var path = Write("long.ogg", bytes);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var pcm = AudioFile.Load(path, 0f);
        Assert.InRange(pcm.SampleFrames, 11025, 20000);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 20_000_000);
    }

    [Fact]
    public void Gain_StopsBeforeTheSoundDistorts()
    {
        var quieter = new[] { 0.5f, -1f };
        AudioFile.ApplyGain(quieter, -6.0206f);
        Assert.Equal(0.25f, quieter[0], 4);

        var louder = new[] { 0.1f, -0.5f };
        AudioFile.ApplyGain(louder, 20f);
        Assert.InRange(louder[1], -1f, -0.98f);
        Assert.Equal(0.2f, louder[0] / -louder[1], 4);

        var alreadyLoud = new[] { 1f };
        AudioFile.ApplyGain(alreadyLoud, 3f);
        Assert.Equal(1f, alreadyLoud[0]);
    }

    [Fact]
    public void Folder_MatchesByName_AndBySoundsJson()
    {
        Write("set/Click.wav");
        Write("set/my_hover.OGG");
        Write("set/notes.txt");
        Write("set/Click.ogg");
        Write("set/sounds.json", """
            {
              // The game's own sound packs use the same file.
              "replace": [
                { "clip": "Hover", "with": "my_hover", "gainDb": -3.5 },
                { "clip": "Calm1", "with": "missing" },
                { "clip": "NoFile" },
              ]
            }
            """);
        var folder = SoundFolder.Read(Path.Combine(_root, "set"));

        Assert.Equal(new[] { "Click", "Hover", "my_hover" }, folder.Replacements.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(-3.5f, folder.Replacements["Hover"].GainDb);
        Assert.Equal(2, folder.Files.Count);
        Assert.Equal(new[] { "Hover", "my_hover" }, folder.Files.Single(f => f.FileName == "my_hover.OGG").Clips.OrderBy(c => c));
        Assert.Equal(3, folder.Problems.Count);
    }

    [Fact]
    public void Folder_WithBrokenSoundsJson_StillUsesFileNames()
    {
        Write("set/Click.wav");
        foreach (var text in new[] { "{ nonsense", "[]", "{\"replace\":5}" })
        {
            Write("set/sounds.json", text);
            var folder = SoundFolder.Read(Path.Combine(_root, "set"));
            Assert.Single(folder.Replacements);
            Assert.Single(folder.Problems);
        }

        Assert.Empty(SoundFolder.Read(Path.Combine(_root, "nowhere")).Files);
    }

    [Fact]
    public void Folder_WhenSoundsJsonGivesAClipAnotherFile_ThatFileCounts()
    {
        Write("set/A.wav");
        Write("set/B.wav");
        Write("set/sounds.json", """{"replace":[{"clip":"A","with":"B"}]}""");
        var folder = SoundFolder.Read(Path.Combine(_root, "set"));
        Assert.Equal("B", folder.Replacements["A"].Name);
        Assert.Empty(folder.Files.Single(f => f.FileName == "A.wav").Clips);
    }

    [Fact]
    public void Library_OwnFilesWinOverSets_AndLaterModsOverEarlier()
    {
        Write("assets/a.mod/Sounds/Loud/Click.wav");
        Write("assets/a.mod/Sounds/Loud/Hover.wav");
        Write("assets/a.mod/Sounds/Quiet/Click.wav");
        Write("assets/b.mod/Sounds/Only/Hover.wav");
        Write("assets/b.mod/Sounds/Only/Horn.wav");
        Write("assets/c.mod/LoadingScreens/x.png");
        Write("user/OpenRH/Sounds/Horn.wav");
        Write("user/OpenRH/Sounds/Click.wav");
        var library = new SoundLibrary(Path.Combine(_root, "user"), Path.Combine(_root, "assets"));
        library.Refresh();
        Assert.Equal(new[] { "a.mod/Loud", "a.mod/Quiet", "b.mod/Only" }, library.Sets.Select(s => $"{s.ModuleId}/{s.Name}"));

        var chosen = new Dictionary<string, string> { ["a.mod"] = "Loud", ["b.mod"] = "Only" };
        var result = library.Choose(id => chosen[id], file => file == "Click.wav");
        Assert.Equal("Loud", FolderOf(result["Click"]));
        Assert.Equal("Only", FolderOf(result["Hover"]));
        Assert.Equal("Sounds", FolderOf(result["Horn"]));

        Assert.Empty(library.Choose(_ => string.Empty, _ => true));

        static string FolderOf(SoundSource source) => Path.GetFileName(Path.GetDirectoryName(source.Path))!;
    }

    [Fact]
    public void OtherCapitals_FindsTheGamesSpelling()
    {
        var clips = new[] { "Click", "Hover" };
        Assert.Equal("Click", SoundLibrary.OtherCapitals("click", clips));
        Assert.Null(SoundLibrary.OtherCapitals("Click", clips));
        Assert.Null(SoundLibrary.OtherCapitals("Clack", clips));
    }

    /// <summary>
    /// Swaps sounds the way the game's SoundSwap does: by clip name, in prefabs and spawned objects alike, with
    /// an undo list that only knows the objects it has changed itself.
    /// </summary>
    private sealed class FakeGame : ISoundGame<FakeClip>
    {
        private readonly List<(FakeObject Owner, FakeClip Clip)> _undo = new();
        private IReadOnlyDictionary<string, FakeClip> _ours = new Dictionary<string, FakeClip>();
        private Dictionary<string, FakeClip> _merged = new();

        public List<FakeObject> Objects { get; } = new();
        public List<FakeClip> OwnClips { get; } = new();
        public Dictionary<string, FakeClip> WeaponMod { get; } = new();
        public Dictionary<string, FakeClip> SoundPack { get; } = new();
        public int Replaced { get; private set; }

        public FakeObject Add(FakeClip clip)
        {
            if (!OwnClips.Contains(clip))
            {
                OwnClips.Add(clip);
            }

            return Spawn(new FakeObject { Clip = clip });
        }

        public FakeObject Spawn(FakeObject prefab)
        {
            var item = new FakeObject { Clip = prefab.Clip };
            Objects.Add(item);
            return item;
        }

        public bool Same(FakeClip a, FakeClip b) => ReferenceEquals(a, b);
        public void Rename(FakeClip clip, string name) => clip.Name = name;
        public FakeClip? Replacement(string clip) => _merged.GetValueOrDefault(clip);

        public IReadOnlyDictionary<string, FakeClip> Originals(IReadOnlyCollection<string> names) =>
            OwnClips.Where(c => names.Contains(c.Name)).GroupBy(c => c.Name).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());

        public void Replace(IReadOnlyDictionary<string, FakeClip> clips)
        {
            Replaced++;
            _ours = clips;
            Refresh();
        }

        /// <summary>What is heard when a copy the swap does not know, such as the main menu's, is played once.</summary>
        public FakeClip PlayCopy(FakeClip copy) => _merged.GetValueOrDefault(copy.Name) ?? copy;

        public void Refresh()
        {
            for (var i = _undo.Count - 1; i >= 0; i--)
            {
                _undo[i].Owner.Clip = _undo[i].Clip;
            }

            _undo.Clear();
            _merged = new[] { WeaponMod, _ours, SoundPack }.SelectMany(m => m).GroupBy(m => m.Key).ToDictionary(g => g.Key, g => g.Last().Value);
            foreach (var item in Objects)
            {
                if (_merged.TryGetValue(item.Clip.Name, out var clip) && clip != item.Clip)
                {
                    _undo.Add((item, item.Clip));
                    item.Clip = clip;
                }
            }
        }
    }

    private sealed class FakeClip
    {
        public FakeClip(string name) => Name = name;
        public string Name { get; set; }
    }

    private sealed class FakeObject
    {
        public FakeClip Clip { get; set; } = null!;
    }

    private readonly FakeGame _game = new();
    private readonly Dictionary<SoundCopy, FakeClip> _clips = new();

    /// <summary>Entries are "game clip=folder/file.wav".</summary>
    private Dictionary<string, SoundCopy> Want(long changed, params string[] entries) => SoundCopy.For(
        entries.Select(e => e.Split('=')).ToDictionary(e => e[0], e => new SoundSource(e[1])),
        source => new SoundVersion(source.Path, 0f, changed, 1));

    private bool Switch(SoundLedger<FakeClip> ledger, Dictionary<string, SoundCopy> wanted)
    {
        foreach (var copy in wanted.Values.Where(c => !_clips.ContainsKey(c)))
        {
            _clips[copy] = new FakeClip(copy.FileName);
        }

        return ledger.Switch(wanted, copy => _clips[copy]);
    }

    [Fact]
    public void Switching_AlsoReachesObjectsSpawnedWhileASetWasOn()
    {
        var (horn, click) = (new FakeClip("Horn"), new FakeClip("Click"));
        var (prefab, other) = (_game.Add(horn), _game.Add(click));
        var ledger = new SoundLedger<FakeClip>(_game);
        var setA = Want(1, "Horn=a/Horn.wav");
        var setB = Want(1, "Horn=b/my_horn.wav", "my_horn=b/my_horn.wav");

        Assert.True(Switch(ledger, setA));
        var during = _game.Spawn(prefab);
        Assert.Same(_clips[setA["Horn"]], during.Clip);
        Assert.Equal("Horn", during.Clip.Name);

        Assert.True(Switch(ledger, setB));
        var duringB = _game.Spawn(prefab);
        Assert.All(new[] { prefab, during, duringB }, o => Assert.Same(_clips[setB["Horn"]], o.Clip));

        Assert.True(Switch(ledger, Want(1)));
        Assert.All(new[] { prefab, during, duringB, _game.Spawn(prefab) }, o => Assert.Same(horn, o.Clip));
        Assert.Same(click, other.Clip);
        Assert.Equal(new[] { "Horn", "Click" }, _game.OwnClips.Select(c => c.Name));

        // The game undoes and repeats everything when another mod changes something.
        _game.Refresh();
        Assert.All(new[] { prefab, during, duringB }, o => Assert.Same(horn, o.Clip));
    }

    [Fact]
    public void Switching_IsAlsoHeardWhereTheGameKeepsItsOwnCopy()
    {
        var (hover, click) = (new FakeClip("Hover"), new FakeClip("Click"));
        var button = (Hover: _game.Add(hover), Click: _game.Add(click));
        var ledger = new SoundLedger<FakeClip>(_game);
        Assert.False(ledger.HasGiven);

        // The menu opened before the set was on ...
        var wanted = Want(1, "Hover=a/my_hover.wav", "Click=a/Click.wav");
        Switch(ledger, wanted);
        Assert.True(ledger.HasGiven);
        Assert.Same(_clips[wanted["Hover"]], _game.PlayCopy(hover));
        Assert.Same(_clips[wanted["Click"]], _game.PlayCopy(click));

        // ... or while it was on, and then it went off.
        var copies = (Hover: button.Hover.Clip, Click: button.Click.Clip);
        Switch(ledger, Want(1));
        Assert.Same(hover, _game.PlayCopy(copies.Hover));
        Assert.Same(click, _game.PlayCopy(copies.Click));
        Assert.Same(hover, _game.PlayCopy(hover));
    }

    [Fact]
    public void Switching_ReusesClips_AndNeverUnloadsWhatTheGameHas()
    {
        _game.Add(new FakeClip("Horn"));
        var ledger = new SoundLedger<FakeClip>(_game);
        var (setA, setB) = (Want(1, "Horn=a/Horn.wav"), Want(1, "Horn=b/Horn.wav"));
        Assert.True(ledger.MayUnload(setA["Horn"]));
        for (var i = 0; i < 20; i++)
        {
            Switch(ledger, setA);
            Assert.Equal("Horn", _clips[setA["Horn"]].Name);
            Switch(ledger, setB);
            Switch(ledger, Want(1));
        }

        Assert.Equal(2, _clips.Count);
        Assert.False(ledger.MayUnload(setA["Horn"]));
        Assert.False(ledger.MayUnload(setB["Horn"]));

        var times = _game.Replaced;
        Assert.False(Switch(ledger, Want(1)));
        Assert.Equal(times, _game.Replaced);
    }

    [Fact]
    public void Switching_ToAChangedFile_ReplacesTheOldVersionEverywhere()
    {
        var horn = new FakeClip("Horn");
        var prefab = _game.Add(horn);
        var ledger = new SoundLedger<FakeClip>(_game);
        var (before, after) = (Want(1, "Horn=own/Horn.wav"), Want(2, "Horn=own/Horn.wav"));
        Switch(ledger, before);
        var spawned = _game.Spawn(prefab);
        Switch(ledger, after);
        Assert.NotSame(_clips[before["Horn"]], _clips[after["Horn"]]);
        Assert.All(new[] { prefab, spawned }, o => Assert.Same(_clips[after["Horn"]], o.Clip));
        Switch(ledger, Want(2));
        Assert.All(new[] { prefab, spawned }, o => Assert.Same(horn, o.Clip));
    }

    [Fact]
    public void Switching_WithOneFileForSeveralClips_GivesEachItsOwnBack()
    {
        var (step1, step2) = (new FakeClip("Step1"), new FakeClip("Step2"));
        var prefabs = new[] { _game.Add(step1), _game.Add(step2) };
        var ledger = new SoundLedger<FakeClip>(_game);
        Switch(ledger, Want(1, "silence=a/silence.wav", "Step1=a/silence.wav", "Step2=a/silence.wav"));
        var spawned = prefabs.Select(_game.Spawn).ToArray();
        Assert.Equal(2, _clips.Count);

        // Only one of them stays replaced.
        Switch(ledger, Want(1, "silence=a/silence.wav", "Step2=a/silence.wav"));
        Assert.Same(step1, spawned[0].Clip);
        Assert.Equal("silence", spawned[1].Clip.Name[..7]);

        Switch(ledger, Want(1));
        Assert.Equal(new[] { step1, step2 }, spawned.Select(o => o.Clip));
    }

    [Fact]
    public void Switching_WhenSeveralGameClipsShareAName_KeepsTheOldSoundRatherThanAWrongOne()
    {
        var (first, second) = (new FakeClip("1"), new FakeClip("1"));
        var (prefab, other) = (_game.Add(first), _game.Add(second));
        var ledger = new SoundLedger<FakeClip>(_game);
        var wanted = Want(1, "1=own/1.wav");
        Switch(ledger, wanted);
        var spawned = _game.Spawn(prefab);
        Switch(ledger, Want(1));
        Assert.Equal((first, second), (prefab.Clip, other.Clip));
        Assert.Same(_clips[wanted["1"]], spawned.Clip);
        Assert.False(ledger.MayUnload(wanted["1"]));

        Switch(ledger, Want(1, "1=b/1.wav"));
        Assert.Same(prefab.Clip, spawned.Clip);
    }

    [Fact]
    public void Switching_LeavesOtherModsInCharge()
    {
        var (horn, gun, pack, weapon) = (new FakeClip("Horn"), new FakeClip("Gun"), new FakeClip("pack horn"), new FakeClip("weapon gun"));
        var (hornPrefab, gunPrefab) = (_game.Add(horn), _game.Add(gun));
        var ledger = new SoundLedger<FakeClip>(_game);
        Switch(ledger, Want(1, "Horn=a/Horn.wav", "Gun=a/bang.wav"));
        var (spawnedHorn, spawnedGun) = (_game.Spawn(hornPrefab), _game.Spawn(gunPrefab));

        // A sound pack that is turned on now wins over us, and a weapon mod is back once we stop.
        _game.SoundPack["Horn"] = pack;
        _game.WeaponMod["Gun"] = weapon;
        _game.Refresh();
        ledger.Correct();
        Assert.All(new[] { hornPrefab, spawnedHorn }, o => Assert.Same(pack, o.Clip));

        Switch(ledger, Want(1));
        Assert.All(new[] { hornPrefab, spawnedHorn }, o => Assert.Same(pack, o.Clip));
        Assert.All(new[] { gunPrefab, spawnedGun }, o => Assert.Same(weapon, o.Clip));

        _game.SoundPack.Clear();
        _game.WeaponMod.Clear();
        _game.Refresh();
        ledger.Correct();
        Assert.All(new[] { hornPrefab, spawnedHorn }, o => Assert.Same(horn, o.Clip));
        Assert.All(new[] { gunPrefab, spawnedGun }, o => Assert.Same(gun, o.Clip));
    }
}
