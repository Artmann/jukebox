using System;
using System.Buffers.Binary;

namespace Jukebox.Launcher.Tray;

// Reads the image directory of an .ico file. Windows can turn one image out
// of it into an icon handle, but it has to be told which one fits the size
// the taskbar wants.
public static class IconFile
{
    private const int EntrySize = 16;
    private const int HeaderSize = 6;

    // Picks the smallest image at least as wide as the requested size, so
    // Windows only ever scales down. Falls back to the largest image.
    public static ReadOnlyMemory<byte> SelectImage(byte[] file, int size)
    {
        ArgumentNullException.ThrowIfNull(file);

        if (file.Length < HeaderSize || BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(2)) != 1)
        {
            throw new FormatException("The icon file isn't a valid .ico file.");
        }

        var count = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(4));

        if (count == 0 || file.Length < HeaderSize + (count * EntrySize))
        {
            throw new FormatException("The icon file doesn't contain any images.");
        }

        var bestIndex = -1;
        var bestWidth = 0;
        var largestIndex = 0;
        var largestWidth = 0;

        for (var index = 0; index < count; index++)
        {
            var width = Width(file, index);

            if (width > largestWidth)
            {
                largestIndex = index;
                largestWidth = width;
            }

            if (width >= size && (bestIndex < 0 || width < bestWidth))
            {
                bestIndex = index;
                bestWidth = width;
            }
        }

        var entry = HeaderSize + ((bestIndex < 0 ? largestIndex : bestIndex) * EntrySize);
        var length = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(entry + 8));
        var offset = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(entry + 12));

        if (length <= 0 || offset < 0 || offset + (long)length > file.Length)
        {
            throw new FormatException("The icon file points at an image outside the file.");
        }

        return file.AsMemory(offset, length);
    }

    // A width of 0 means 256 pixels, because the field is a single byte.
    private static int Width(byte[] file, int index)
    {
        var width = file[HeaderSize + (index * EntrySize)];

        return width == 0 ? 256 : width;
    }
}
