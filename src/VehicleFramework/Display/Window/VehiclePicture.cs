using System.Buffers.Binary;
using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// A vehicle's picture (<see cref="VehicleDefinition.Picture"/>) as the windows show it.
/// </summary>
static class VehiclePicture
{
    /// <summary>
    /// How strongly the picture shows.
    /// </summary>
    internal const string Alpha = "0.9";

    /// <summary>
    /// The sizes of the pictures read so far by file (null: unreadable).
    /// </summary>
    static readonly Dictionary<string, Vector2?> s_pictures = new(StringComparer.Ordinal);

    /// <summary>
    /// The proportion the vehicle's picture is drawn in, the image file's own (null: it has none that can be read).
    /// </summary>
    internal static Vector2? Shape(VehicleDefinition d)
    {
        if (d.Picture is not { Length: > 0 } file) return null;
        if (!s_pictures.TryGetValue(file, out var size)) s_pictures[file] = size = PngSize(file);

        return size;
    }

    /// <summary>
    /// A PNG file's width and height from its header; null when it is none.
    /// </summary>
    static Vector2? PngSize(string file)
    {
        // The signature (8 bytes), the first chunk's length and type (8), then the width and the height, big-endian.
        const int Header = 24, WidthAt = 16, HeightAt = 20;
        try
        {
            using var stream = File.OpenRead(file);
            Span<byte> head = stackalloc byte[Header];
            if (stream.ReadAtLeast(head, Header, throwOnEndOfStream: false) < Header || head[1] != 'P' || head[2] != 'N' || head[3] != 'G') return null;

            int width = BinaryPrimitives.ReadInt32BigEndian(head[WidthAt..]), height = BinaryPrimitives.ReadInt32BigEndian(head[HeightAt..]);
            return width > 0 && height > 0 ? new Vector2(width, height) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
