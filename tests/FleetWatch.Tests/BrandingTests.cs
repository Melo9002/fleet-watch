using FleetWatch.Web.Branding;
using FleetWatch.Web.Configuration;

namespace FleetWatch.Tests;

public sealed class BrandingTests
{
    private const string PixelPng =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+ip1sAAAAASUVORK5CYII=";

    [Fact]
    public void AbsentBrandingUsesFleetWatchIdentity()
    {
        var branding = BrandingResolver.Resolve(new());
        Assert.Equal("FleetWatch", branding.DisplayName);
        Assert.Equal("#2563eb", branding.AccentColor);
        Assert.Null(branding.Logo);
    }

    [Fact]
    public void UsesValidCustomNameColorAndPng()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.FilePath("synthetic.png");
        var pixel = Convert.FromBase64String(PixelPng);
        File.WriteAllBytes(path, pixel);
        var branding = BrandingResolver.Resolve(new()
        {
            OrganizationName = " Example Lab ",
            AccentColor = "#345678",
            LogoPath = path
        });
        Assert.Equal("Example Lab", branding.DisplayName);
        Assert.Equal("#345678", branding.AccentColor);
        Assert.Equal(pixel, branding.Logo);
    }

    [Fact]
    public void InvalidOrMissingLogoAndUnsafeColorFallBack()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.FilePath("invalid.png");
        File.WriteAllText(path, new string('x', 60));
        var settings = new BrandingSettings { LogoPath = path, AccentColor = "red; color: blue" };
        var branding = BrandingResolver.Resolve(settings);
        Assert.Null(branding.Logo);
        Assert.Equal("#2563eb", branding.AccentColor);
        settings.LogoPath = directory.FilePath("missing.png");
        Assert.Null(BrandingResolver.Resolve(settings).Logo);
    }

    [Fact]
    public void CorruptImageDataFallsBackEvenWhenPngHeadersAreIntact()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.FilePath("corrupt.png");
        var pixel = Convert.FromBase64String(PixelPng);
        pixel[45] ^= 1;
        File.WriteAllBytes(path, pixel);
        Assert.Null(BrandingResolver.Resolve(new() { LogoPath = path }).Logo);
    }
}
