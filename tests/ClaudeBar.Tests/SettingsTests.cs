using System.Collections.Generic;
using System.Text.Json;
using ClaudeBar.Services;
using Xunit;

namespace ClaudeBar.Tests;

public class SettingsTests
{
    [Theory]
    [InlineData("{\"historyRange\":2147483648}", 5)]
    [InlineData("{\"historyRange\":1.5}", 5)]
    [InlineData("{\"historyRange\":1}", 1)]
    public void Saved_history_range_uses_the_default_when_its_number_is_invalid(string json, int expected)
    {
        var settings = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

        Assert.Equal(expected, Settings.GetInt(settings, "historyRange", defaultValue: 5));
    }
}
