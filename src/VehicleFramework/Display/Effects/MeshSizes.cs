using System.Numerics;
using Meitou.Modding;

namespace VehicleFramework.Display;

/// <summary>
/// The middles and half sizes of mesh files, read from their bounds (the engine gives a mod no mesh sizes): looked for in the
/// installed mods' folders, once each.
/// </summary>
sealed class MeshSizes(ModContext mod)
{
    /// <summary>
    /// The size taken for a mesh whose file is not found or has no bounds (units).
    /// </summary>
    static readonly Vector3 Unknown = new(4, 4, 4);

    readonly Dictionary<string, (Vector3 Centre, Vector3 Half)> _known = [];

    internal (Vector3 Centre, Vector3 Half) Of(string mesh)
    {
        if (_known.TryGetValue(mesh, out var known)) return known;

        var size = (Vector3.Zero, Unknown);
        try
        {
            if (Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(mod.Folder)) is { } mods
                && Directory.EnumerateDirectories(mods).Select(d => Path.Combine(d, mesh)).FirstOrDefault(File.Exists) is { } file
                && Bounds(File.ReadAllBytes(file)) is { } read)
                size = read;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            mod.Log($"the size of {mesh} can't be read, a blast throws it as a small piece: {e.Message}");
        }

        return _known[mesh] = size;
    }

    /// <summary>
    /// An Ogre mesh file's bounds chunk (id 0x9000: least and most corner, radius), the last one in it.
    /// </summary>
    static (Vector3, Vector3)? Bounds(byte[] file)
    {
        ReadOnlySpan<byte> head = [0x00, 0x90, 0x22, 0x00, 0x00, 0x00];
        int at = file.AsSpan().LastIndexOf(head);
        if (at < 0 || at + 30 > file.Length) return null;

        float F(int n) => BitConverter.ToSingle(file, at + 6 + 4 * n);
        Vector3 least = new(F(0), F(1), F(2)), most = new(F(3), F(4), F(5));
        return ((least + most) / 2, (most - least) / 2);
    }
}
