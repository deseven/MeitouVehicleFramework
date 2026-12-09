using System.Numerics;
using System.Reflection;
using Meitou.Data.World;
using Meitou.Game.Audio;
using Meitou.Simulation.Ground;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The ground types the vehicles read: the engine's, with the game data's tenth type taken as ash. The Ashlands' floor (and some gravels and
/// cracked layers elsewhere) is that type, 9, past the nine the engine gives mods (<c>HostGroundTypes</c> answers it with none, which the
/// vehicles took for dirt), where the engine's own ash, <see cref="GroundType.Snow"/>, is only the Ashlands' slopes. The type is read from the
/// engine's ground map (<see cref="GroundSurfaces"/>, the one the footsteps and the engine's answer read), found once through its internals;
/// game data only, so the same in every run. See PATCHES.md, "Ash ground".
/// </summary>
internal sealed class AshGround : IGroundTypes
{
    /// <summary>
    /// The game data's ground type the engine leaves out.
    /// </summary>
    const int Ash = 9;

    /// <summary>
    /// The engine's ground types.
    /// </summary>
    readonly IGroundTypes _inner;
    /// <summary>
    /// The engine's host and the database its ground map is made of.
    /// </summary>
    readonly object _host, _db;
    /// <summary>
    /// The host's sound field and its getter of the ground map.
    /// </summary>
    readonly FieldInfo _sound;
    readonly MethodInfo _surfacesOf;
    /// <summary>
    /// The ground map, once the host has it.
    /// </summary>
    GroundSurfaces? _surfaces;
    /// <summary>
    /// Off after a fault.
    /// </summary>
    bool _off;

    AshGround(IGroundTypes inner, object host, object db, FieldInfo sound, MethodInfo surfacesOf)
    {
        (_inner, _host, _db, _sound, _surfacesOf) = (inner, host, db, sound, surfacesOf);
    }

    /// <summary>
    /// The engine's ground types with ash as above, or as they are (logging why) where the engine's internals are not as expected; null stays
    /// null (a world with no ground types).
    /// </summary>
    internal static IGroundTypes? Over(IGroundTypes? inner)
    {
        if (inner is null) return null;

        const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var type = inner.GetType();
        if (type.Name != "HostGroundTypes") return inner;

        var host = type.GetFields(any).SingleOrDefault(f => f.FieldType.Name == "GameHost");
        var db = type.GetFields(any).SingleOrDefault(f => f.FieldType.Name == "GameDatabase");
        var sound = host?.FieldType.GetField("Sound", any);
        var surfacesOf = sound?.FieldType.GetMethod("GroundSurfacesOf", any);
        if (host?.GetValue(inner) is not { } h || db?.GetValue(inner) is not { } d || sound is null || surfacesOf is null
            || surfacesOf.ReturnType != typeof(GroundSurfaces))
        {
            Texts.Mod?.LogError("the Ashlands count as dirt for the vehicles: the engine's ground map was not found.");
            return inner;
        }

        return new AshGround(inner, h, d, sound, surfacesOf);
    }

    public GroundType? Terrain(float x, float z) => _inner.Terrain(x, z) ?? Ninth(s => s.At(x, z));

    public GroundType? Terrain(float x, float z, float steepness) => _inner.Terrain(x, z, steepness) ?? Ninth(s => s.At(x, z, steepness));

    public GroundType? Building(Vector3 point, bool inside) => _inner.Building(point, inside);

    /// <summary>
    /// Ash where the map's type is the one the engine leaves out, else none (as the engine answered).
    /// </summary>
    GroundType? Ninth(Func<GroundSurfaces, int> type)
    {
        if (_off) return null;

        try
        {
            if (_surfaces is null && _sound.GetValue(_host) is { } sound) _surfaces = (GroundSurfaces?)_surfacesOf.Invoke(sound, [_db]);
            return _surfaces is { } surfaces && type(surfaces) == Ash ? GroundType.Snow : null;
        }
        catch (Exception e)
        {
            _off = true;
            Texts.Mod?.LogError("the Ashlands count as dirt for the vehicles: " + e.Message);
            return null;
        }
    }
}
