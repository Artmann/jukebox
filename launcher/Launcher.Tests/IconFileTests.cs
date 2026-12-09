using System;
using System.IO;
using System.Linq;
using Jukebox.Launcher.Tray;
using Xunit;

namespace Jukebox.Launcher.Tests;

public class IconFileTests
{
    [Theory]
    [InlineData(16, new byte[] { 16 })]
    [InlineData(20, new byte[] { 32 })]
    [InlineData(32, new byte[] { 32 })]
    [InlineData(48, new byte[] { 0 })]
    [InlineData(512, new byte[] { 0 })]
    public void PicksTheSmallestImageThatFits(int size, byte[] expected)
    {
        var file = BuildIcon(32, 16, 0);

        Assert.Equal(expected, IconFile.SelectImage(file, size).ToArray());
    }

    [Fact]
    public void ReadsTheBundledTrayIcon()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Launcher", "Assets", "tray-running.ico");
        var image = IconFile.SelectImage(File.ReadAllBytes(path), 24);

        Assert.NotEqual(0, image.Length);
    }

    [Fact]
    public void RejectsFilesThatArentIcons()
    {
        var error = Assert.Throws<FormatException>(() => IconFile.SelectImage(new byte[] { 0, 0, 2, 0, 1, 0 }, 16));

        Assert.Equal("The icon file isn't a valid .ico file.", error.Message);
    }

    [Fact]
    public void RejectsEntriesThatPointOutsideTheFile()
    {
        var file = BuildIcon(16);

        file[6 + 12] = 200;

        var error = Assert.Throws<FormatException>(() => IconFile.SelectImage(file, 16));

        Assert.Equal("The icon file points at an image outside the file.", error.Message);
    }

    // Each image is a single byte holding its width, so a test can tell which
    // one was picked.
    private static byte[] BuildIcon(params byte[] widths)
    {
        var header = new byte[] { 0, 0, 1, 0, (byte)widths.Length, 0 };
        var dataStart = 6 + (widths.Length * 16);
        var entries = widths.SelectMany((width, index) =>
        {
            var entry = new byte[16];

            entry[0] = width;
            entry[1] = width;
            BitConverter.GetBytes(1).CopyTo(entry, 8);
            BitConverter.GetBytes(dataStart + index).CopyTo(entry, 12);

            return entry;
        });

        return header.Concat(entries).Concat(widths).ToArray();
    }
}
