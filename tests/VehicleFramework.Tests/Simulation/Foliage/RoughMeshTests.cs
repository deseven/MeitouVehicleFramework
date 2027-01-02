using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Paths;

/// <summary>
/// The fewer triangles of a drawn mesh that is neither a plant nor a stone (<see cref="RoughMesh"/>), and what of the map vehicles drive through
/// (<see cref="DriveThrough"/>).
/// </summary>
public class RoughMeshTests
{
    /// <summary>
    /// A closed ball of so many rings and sides.
    /// </summary>
    static Vector3[] Ball(float radius, int rings, int sides)
    {
        Vector3 At(int ring, int side) => radius * new Vector3(MathF.Sin(MathF.PI * ring / rings) * MathF.Cos(MathF.Tau * (side % sides) / sides), MathF.Cos(MathF.PI * ring / rings),
            MathF.Sin(MathF.PI * ring / rings) * MathF.Sin(MathF.Tau * (side % sides) / sides));
        var corners = new List<Vector3>();
        for (int i = 0; i < rings; i++)
            for (int k = 0; k < sides; k++)
                corners.AddRange([At(i, k), At(i, k + 1), At(i + 1, k + 1), At(i, k), At(i + 1, k + 1), At(i + 1, k)]);

        return [.. corners];
    }

    [Fact]
    public void AMeshKeepsItsFormInFewTriangles()
    {
        const int most = 120;
        var rough = RoughMesh.Within(Ball(100, 40, 80), most);

        Assert.InRange(rough.Length, 3 * most / 4, 3 * most);
        Assert.Equal(0, rough.Length % 3);
        Assert.All(rough, p => Assert.InRange(p.Length(), 60, 101));
        Assert.All((Vector3[])[Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ], way => Assert.True(rough.Max(p => Vector3.Dot(p, way)) > 60));
    }

    [Fact]
    public void ABrokenMeshIsNothing()
    {
        Assert.Empty(RoughMesh.Within([], 10));
        Assert.Empty(RoughMesh.Within([.. Enumerable.Repeat(new Vector3(float.NaN), 60)], 10));
        Assert.Empty(RoughMesh.Within([.. Enumerable.Repeat(Vector3.One, 60)], 10));
    }

    /// <summary>
    /// One mesh, two records: the owner let vehicles through one of them alone.
    /// </summary>
    [Fact]
    public void WhatVehiclesDriveThroughGoesByRecord()
    {
        Assert.True(DriveThrough.Has("3228-Newwworld.mod"));
        Assert.False(DriveThrough.Has("3226-Newwworld.mod"));
        Assert.False(DriveThrough.Has(""));
    }
}
