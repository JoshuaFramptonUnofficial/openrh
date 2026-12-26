using OpenRH.API.Overlay;
using OpenRH.Overlay.Logic;
using Xunit;

namespace OpenRH.Tests;

public sealed class KeyComboTests
{
    [Theory]
    [InlineData("Insert", "Insert")]
    [InlineData("ctrl + insert", "Ctrl+insert")]
    [InlineData("Alt+Shift+Ctrl+F12", "Ctrl+Shift+Alt+F12")]
    public void TryParse_ReadsKeysAndCombinations_InOneOrder(string text, string expected)
    {
        Assert.True(RhKeyCombo.TryParse(text, out var combo));
        Assert.Equal(expected, combo.ToString());
        Assert.True(RhKeyCombo.TryParse(combo.ToString(), out var again));
        Assert.Equal(combo, again);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Ctrl+")]
    [InlineData("+Insert")]
    [InlineData("Insert+F8")]
    public void TryParse_RejectsWhatIsNoCombination(string? text) => Assert.False(RhKeyCombo.TryParse(text, out _));

    [Fact]
    public void KeyCombination_IsSeparateFromKeyBind()
    {
        var settings = new Dictionary<string, object?>();
        var setting = new OpenRH.API.Settings.RhSetting<string>(new MemoryStore(settings), "a", "Key", "Insert");
        var page = new RhOverlayRegistry().AddPage("a", "Keys").KeyBind("One", setting).KeyCombination("Two", setting);
        var keys = page.Controls.Cast<RhKeyBind>().ToArray();
        Assert.Equal(new[] { false, true }, keys.Select(k => k.AllowsCombination));

        keys[1].Set("Ctrl+Insert");
        Assert.Equal("Ctrl+Insert", setting.Value);
        Assert.Equal("Insert", keys[1].Default);
    }

    [Theory]
    [InlineData("Alt+F4")]
    [InlineData("Alt+Tab")]
    [InlineData("LeftWindows")]
    [InlineData("Ctrl+Escape")]
    public void Advice_RefusesKeysOfWindowsAndEsc(string text) => Assert.NotNull(KeyAdvice.Refuse(Parse(text)));

    [Theory]
    [InlineData("Insert", false)]
    [InlineData("Ctrl+Insert", false)]
    [InlineData("Ctrl+Home", false)]
    [InlineData("Period", false)]
    [InlineData("Home", true)]
    [InlineData("F12", true)]
    [InlineData("F8", true)]
    [InlineData("w", true)]
    [InlineData("Ctrl+W", true)]
    [InlineData("Shift+Tab", true)]
    public void Advice_WarnsOnlyAboutKeysThatAreTaken(string text, bool warns)
    {
        Assert.Null(KeyAdvice.Refuse(Parse(text)));
        Assert.Equal(warns, KeyAdvice.Warn(Parse(text)) is not null);
    }

    [Fact]
    public void Prompt_KeepsTheLastGoodKey_AndEnterAnswers()
    {
        var prompt = new KeyPrompt("Insert", KeyAdvice.Warn);
        Assert.Equal("Insert", prompt.Candidate);

        Assert.False(prompt.Press(Parse("Ctrl+Period")));
        Assert.Equal("Ctrl+Period", prompt.Candidate);
        Assert.Null(prompt.Note);

        Assert.False(prompt.Press(Parse("Alt+F4")));
        Assert.Equal("Ctrl+Period", prompt.Candidate);
        Assert.NotNull(prompt.Note);

        Assert.False(prompt.Press(Parse("Ctrl+Enter")));
        Assert.Equal("Ctrl+Enter", prompt.Candidate);
        Assert.True(prompt.Press(Parse("Enter")));
        Assert.Equal("Ctrl+Enter", prompt.Candidate);
        Assert.Equal("Insert", prompt.Current);
    }

    [Fact]
    public void Clash_FindsTheSameKeyOfAnotherMod()
    {
        var registry = new RhOverlayRegistry();
        var store = new MemoryStore(new Dictionary<string, object?>());
        registry.AddPage("tanks", "Tanks")
            .KeyBind("Lock target", new OpenRH.API.Settings.RhSetting<string>(store, "tanks", "Lock", "Period"))
            .KeyCombination("Map", new OpenRH.API.Settings.RhSetting<string>(store, "tanks", "Map", "Ctrl+Home"));

        Assert.Contains("Lock target", KeyAdvice.Clash(Parse("Period"), registry.Pages));
        Assert.Contains("Lock target", KeyAdvice.Clash(Parse("Ctrl+Period"), registry.Pages));
        Assert.Contains("Map", KeyAdvice.Clash(Parse("Ctrl+Home"), registry.Pages));
        Assert.Null(KeyAdvice.Clash(Parse("Home"), registry.Pages));
        Assert.Null(KeyAdvice.Clash(Parse("Insert"), registry.Pages));

        var own = registry.Pages[0].Controls.OfType<RhKeyBind>().First();
        Assert.Null(KeyAdvice.Clash(Parse("Period"), registry.Pages, own));
    }

    private static RhKeyCombo Parse(string text)
    {
        Assert.True(RhKeyCombo.TryParse(text, out var combo));
        return combo;
    }

    private sealed class MemoryStore : OpenRH.API.Settings.IRhSettingsStore
    {
        private readonly Dictionary<string, object?> _values;

        public MemoryStore(Dictionary<string, object?> values) => _values = values;

        public T GetOrCreate<T>(string moduleId, string key, T defaultValue, string? description = null) =>
            _values.TryGetValue(key, out var value) ? (T)value! : defaultValue;

        public void Set<T>(string moduleId, string key, T value) => _values[key] = value;

        public void Save(string moduleId)
        {
        }
    }
}
