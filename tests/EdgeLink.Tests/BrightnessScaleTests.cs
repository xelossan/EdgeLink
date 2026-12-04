using EdgeLink.Core;

namespace EdgeLink.Tests;

public class BrightnessScaleTests {
    [Theory]
    [InlineData(0, 0, 100, 0)]
    [InlineData(55, 0, 100, 55)]
    [InlineData(128, 0, 255, 50)]
    [InlineData(0.3, 0, 1, 30)]
    [InlineData(20, 10, 30, 50)]
    [InlineData(-5, 0, 100, 0)]
    [InlineData(120, 0, 100, 100)]
    public void Device_values_become_percentages(double value, double min, double max, int percent) =>
        Assert.Equal(percent, BrightnessScale.ToPercent(value, min, max));

    [Theory]
    [InlineData(50, 0, 255, 1, 128)]
    [InlineData(30, 0, 1, 0.01, 0.3)]
    [InlineData(33, 0, 100, 5, 35)]
    [InlineData(100, 10, 30, 1, 30)]
    [InlineData(150, 0, 100, 1, 100)]
    public void Percentages_become_device_values_on_the_devices_step(int percent, double min, double max, double step, double value) =>
        Assert.Equal(value, BrightnessScale.FromPercent(percent, min, max, step));

    [Fact]
    public void A_degenerate_range_does_not_divide_by_zero()
    {
        Assert.Equal(0, BrightnessScale.ToPercent(5, 5, 5));
        Assert.Equal(5, BrightnessScale.FromPercent(70, 5, 5));
    }

    [Fact]
    public void Old_configs_without_brightness_settings_default_to_automatic()
    {
        var path = Path.Combine(Path.GetTempPath(), $"edgelink-test-{Guid.NewGuid():N}.json");
        try {
            File.WriteAllText(path, """{ "Monitors": [ { "Label": "PHL" } ] }""");
            var config = new ConfigStore(path).Load();

            Assert.Equal(BrightnessControl.Auto, config.Monitors[0].BrightnessControl);
            Assert.Equal("", config.Monitors[0].BrightnessEntity);
            Assert.Equal("", config.Settings.HomeAssistantUrl);
        }
        finally {
            File.Delete(path);
        }
    }
}
