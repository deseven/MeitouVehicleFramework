using System.Globalization;
using System.Numerics;
using Meitou.Data.World;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// What a blast tears off a vehicle. The first blast throws its wheels, its components' meshes, its
/// rotors and the buildings that stood on its deck (<see cref="VehicleSnapshot.Blown"/>); every blast throws scrap (the game's iron
/// plates and bars, <see cref="MostScrap"/> a vehicle and <see cref="MostScrapInAll"/> in all). Each piece flies from where it was,
/// tumbling, falls on the ground sampled round the blast (<see cref="BlastFloor"/>; through water to the bed, slowly), bounces,
/// slides out, turns onto its flat side and stays there, until the camera is <see cref="Far"/> from it (no
/// vanishing while one looks). Display only: the pieces touch nothing and are not saved; a piece that lies costs its draw alone.
/// </summary>
sealed class BlastDebris(ModContext mod)
{
    /// <summary>
    /// Gravity (units/s²), the share of its fall a piece bounces back with and of its level speed and spin it keeps at a bounce, the
    /// fall under which it stays down, how fast it slows sliding on the ground (units/s²) and how fast it turns flat (per second).
    /// </summary>
    const float Gravity = 98.1f, Bounce = 0.45f, Keep = 0.7f, Rest = 15, Slide = 60, Tip = 6;
    /// <summary>
    /// Under water: the share of gravity left and the drag (per second).
    /// </summary>
    const float Sink = 0.25f, WaterDrag = 2.5f;
    /// <summary>
    /// The level and upward speeds a piece is thrown at (units/s), its tumble (radians/s), the size (its longest half, units) from
    /// which a piece is thrown slower in proportion (down to <see cref="SlowLeast"/>), and how far from the camera's target a
    /// vehicle's pieces are dropped (units).
    /// </summary>
    const float OutLeast = 20, OutMost = 110, UpLeast = 30, UpMost = 120, Tumble = 12, Big = 6, SlowLeast = 0.3f, Far = 6000;
    /// <summary>
    /// The scrap of one blast (least, most), of one vehicle and of all vehicles (the oldest wreck's goes first).
    /// </summary>
    const int ScrapLeast = 4, ScrapMost = 7, MostScrap = 28, MostScrapInAll = 140;
    /// <summary>
    /// How far from the blast's point scrap starts, sideways and up (units), and the least of its width's share of its length.
    /// </summary>
    const float ScrapSpread = 4, ScrapWidthLeast = 0.6f;
    /// <summary>
    /// A building piece's bounce radius and its size for the throw's slowing (units).
    /// </summary>
    const float BuildingRadius = 4, BuildingThrowSize = 8;
    /// <summary>
    /// The largest bounce radius of a box-like piece (units) and the widest aside a piece is thrown from its way off the blast (radians).
    /// </summary>
    const float BounceRadiusMost = 8, AsideMost = 0.6f;
    /// <summary>
    /// The scrap meshes of the game with their half sizes (units of the mesh), and the sizes they are thrown at (units: a plate's
    /// side, a bar's length).
    /// </summary>
    static readonly (string Mesh, Vector3 Half, float Least, float Most)[] Scrap =
    [
        ("metal1.mesh", new(0.5f, 0.05f, 0.5f), 3, 9),
        ("metal2.mesh", new(0.5f, 0.05f, 0.5f), 3, 9),
        ("metal3.mesh", new(0.5f, 0.05f, 0.5f), 2, 6),
        ("bar1.mesh", new(0.08f, 0.78f, 0.08f), 5, 12),
        ("bar2.mesh", new(0.03f, 0.71f, 0.03f), 5, 14),
    ];

    /// <summary>
    /// A piece off its vehicle: a mesh (<see cref="Shape"/> puts its middle at the origin) or a building record, about its middle
    /// <see cref="At"/>. It bounces as a ball of <see cref="Radius"/> and comes to lie with its own <see cref="Flat"/> axis upright,
    /// its middle <see cref="Lying"/> over the ground (<see cref="Upright"/>: never upside down).
    /// </summary>
    sealed class Piece
    {
        public string? Mesh, Building;
        public Matrix4x4 Shape = Matrix4x4.Identity;
        public Vector3 At, Velocity, Axis, Flat = Vector3.UnitY;
        public Quaternion Turn = Quaternion.Identity;
        public float Spin, Radius, Lying;
        public bool Upright, IsScrap, Down, Still;
    }

    sealed class Wreck(BlastFloor floor, long order)
    {
        public readonly BlastFloor Floor = floor;
        public readonly long Order = order;
        public readonly List<Piece> Pieces = [];
        public int Scrap;
    }

    readonly Dictionary<VehicleId, Wreck> _wrecks = [];
    readonly List<ModMesh> _meshes = [];
    readonly MeshSizes _sizes = new(mod);
    long _order;

    /// <summary>
    /// A blast of <paramref name="v"/>: scrap from its point, and with the first one everything that comes off.
    /// </summary>
    internal void Throw(VehicleSnapshot v, int seed)
    {
        if (v.BlastFloor is not { } floor) return;

        var rng = new Random(seed);
        if (!_wrecks.TryGetValue(v.Id, out var wreck) || v.BlastTick == v.WreckedTick) _wrecks[v.Id] = wreck = new Wreck(floor, _order++);
        if (v.BlastTick == v.WreckedTick)
        {
            Wheels(v, wreck, rng);
            Components(v, wreck, rng);
            Rotors(v, wreck, rng);
            foreach (var site in v.Blown)
                wreck.Pieces.Add(Thrown(v, rng, new Piece { Building = site.Record, At = site.Position, Turn = site.Rotation, Radius = BuildingRadius, Upright = true }, BuildingThrowSize));
        }

        // Scrap, by the blast's place on a hull under water too: it is thrown up from the surface.
        int count = Math.Min(rng.Next(ScrapLeast, ScrapMost + 1), MostScrap - wreck.Scrap);
        var from = v.BlastPoint with { Y = MathF.Max(v.BlastPoint.Y, WorldWater.Height) };
        for (int n = 0; n < count; n++)
        {
            var (mesh, half, least, most) = Scrap[rng.Next(Scrap.Length)];
            float size = Between(rng, least, most) / (2 * MathF.Max(half.X, MathF.Max(half.Y, half.Z)));
            var scale = new Vector3(size) * new Vector3(Between(rng, ScrapWidthLeast, 1), 1, Between(rng, ScrapWidthLeast, 1));
            var piece = new Piece
            {
                Mesh = mesh,
                Shape = Matrix4x4.CreateScale(scale),
                At = from + new Vector3(Between(rng, -ScrapSpread, ScrapSpread), Between(rng, 0, ScrapSpread), Between(rng, -ScrapSpread, ScrapSpread)),
                Turn = Quaternion.CreateFromYawPitchRoll(Between(rng, 0, MathF.Tau), Between(rng, 0, MathF.Tau), 0),
                IsScrap = true,
            };
            Sized(piece, half * scale);
            wreck.Pieces.Add(Thrown(v, rng, piece, 0, around: true));
        }

        wreck.Scrap += count;
        Trim();
    }

    /// <summary>
    /// Each drawn wheel, from where it stood: it comes to lie on its side.
    /// </summary>
    static void Wheels(VehicleSnapshot v, Wreck wreck, Random rng)
    {
        for (int w = 0; w < v.Definition.Wheels.Count && w < v.Wheels.Length; w++)
        {
            var wheel = v.Definition.Wheels[w];
            if (wheel.Mesh is not { } mesh) continue;

            var (centre, turn) = VehicleDrawing.WheelPose(wheel, v.Wheels[w]);
            wreck.Pieces.Add(Thrown(v, rng, new Piece
            {
                Mesh = mesh,
                Shape = Matrix4x4.CreateScale(wheel.MeshScale),
                At = v.World(centre),
                Turn = v.Rotation * turn,
                Flat = Vector3.UnitX,
                Radius = wheel.Radius,
                Lying = wheel.TreadWidth / 2,
            }, 0));
        }
    }

    /// <summary>
    /// The meshes of its installed components, each about its own middle.
    /// </summary>
    void Components(VehicleSnapshot v, Wreck wreck, Random rng)
    {
        foreach (var part in v.Definition.Debris)
        {
            var (centre, half) = _sizes.Of(part.Mesh);
            var turn = v.Rotation * part.Rotation;
            var piece = new Piece
            {
                Mesh = part.Mesh,
                Shape = Matrix4x4.CreateTranslation(-centre) * Matrix4x4.CreateScale(part.Scale),
                At = v.World(part.Offset + Vector3.Transform(centre * part.Scale, part.Rotation)),
                Turn = turn,
            };
            Sized(piece, half * part.Scale);
            wreck.Pieces.Add(Thrown(v, rng, piece, MathF.Max(half.X, MathF.Max(half.Y, half.Z)) * part.Scale));
        }
    }

    void Rotors(VehicleSnapshot v, Wreck wreck, Random rng)
    {
        if (v.Definition.Flight is not { } flight) return;

        foreach (var rotor in flight.Rotors)
        {
            var (centre, half) = _sizes.Of(rotor.Mesh);
            var piece = new Piece
            {
                Mesh = rotor.Mesh,
                Shape = Matrix4x4.CreateTranslation(-centre),
                At = v.World(rotor.Position + centre),
                Turn = v.Rotation,
            };
            Sized(piece, half);
            wreck.Pieces.Add(Thrown(v, rng, piece, MathF.Max(half.X, MathF.Max(half.Y, half.Z))));
        }
    }

    /// <summary>
    /// A box-like piece of <paramref name="half"/> sizes: it lies on its largest face and bounces as a ball of its middle size.
    /// </summary>
    static void Sized(Piece piece, Vector3 half)
    {
        float least = MathF.Min(half.X, MathF.Min(half.Y, half.Z)), most = MathF.Max(half.X, MathF.Max(half.Y, half.Z));
        piece.Flat = least == half.X ? Vector3.UnitX : least == half.Y ? Vector3.UnitY : Vector3.UnitZ;
        piece.Lying = least;
        piece.Radius = MathF.Max(least, MathF.Min(half.X + half.Y + half.Z - least - most, BounceRadiusMost));
    }

    /// <summary>
    /// <paramref name="piece"/> sent off: away from the blast's point (<paramref name="around"/>: any way, it starts at the point)
    /// up to 35 degrees aside, up and tumbling at speeds of its own, one of <paramref name="size"/> over <see cref="Big"/> slower.
    /// </summary>
    static Piece Thrown(VehicleSnapshot v, Random rng, Piece piece, float size, bool around = false)
    {
        var away = (piece.At - v.BlastPoint) with { Y = 0 };
        away = !around && away.LengthSquared() > 1 ? Vector3.Normalize(away) : Vector3.Transform(Vector3.UnitX, v.Rotation);
        away = Vector3.Transform(away, Quaternion.CreateFromAxisAngle(Vector3.UnitY, around ? Between(rng, 0, MathF.Tau) : Between(rng, -AsideMost, AsideMost)));
        float slow = Math.Clamp(Big / MathF.Max(size, 0.01f), SlowLeast, 1);
        piece.Velocity = (away * Between(rng, OutLeast, OutMost) + Vector3.UnitY * Between(rng, UpLeast, UpMost)) * slow;
        piece.Axis = Vector3.Normalize(new Vector3(Between(rng, -1, 1), Between(rng, -0.3f, 0.3f), Between(rng, -1, 1)) + Vector3.UnitX * 0.01f);
        piece.Spin = Between(rng, -Tumble, Tumble) * slow;
        return piece;
    }

    /// <summary>
    /// Over <see cref="MostScrapInAll"/>: the oldest wrecks lose their scrap.
    /// </summary>
    void Trim()
    {
        int all = _wrecks.Values.Sum(w => w.Scrap);
        foreach (var wreck in _wrecks.Values.OrderBy(w => w.Order))
        {
            if (all <= MostScrapInAll) return;

            all -= wreck.Scrap;
            wreck.Pieces.RemoveAll(p => p.IsScrap);
            wreck.Scrap = 0;
        }
    }

    /// <summary>
    /// <paramref name="dt"/> game seconds on: each piece moved until it lies still, and drawn; a vehicle's pieces far from
    /// <paramref name="camera"/> (its target) are dropped.
    /// </summary>
    internal void Update(float dt, Vector3 camera)
    {
        foreach (var (id, wreck) in _wrecks.ToArray())
        {
            if (wreck.Pieces.Count == 0 || Vector3.DistanceSquared(wreck.Pieces[0].At, camera) > Far * Far)
            {
                _wrecks.Remove(id);
                continue;
            }

            string key = id.Value.ToString(CultureInfo.InvariantCulture);
            _meshes.Clear();
            for (int n = 0; n < wreck.Pieces.Count; n++)
            {
                var p = wreck.Pieces[n];
                if (!p.Still) Move(p, wreck.Floor, dt);
                var pose = p.Shape * Matrix4x4.CreateFromQuaternion(p.Turn) * Matrix4x4.CreateTranslation(p.At);
                if (p.Mesh is { } mesh) _meshes.Add(new ModMesh(mesh, pose));
                else mod.Meshes.DrawBuilding("debris " + key + " " + n.ToString(CultureInfo.InvariantCulture), p.Building!, pose);
            }

            mod.Meshes.Draw("debris " + key, _meshes, VehicleDrawing.BurntTint);
        }
    }

    /// <summary>
    /// One piece's step: in the air it falls and tumbles (in water slowly) and bounces off the ground; down, it slides to a stop
    /// while it turns its flat axis upright and sinks to lie on it; then it is still for good.
    /// </summary>
    static void Move(Piece p, BlastFloor floor, float dt)
    {
        float ground = floor.At(p.At.X, p.At.Z);
        if (!p.Down)
        {
            bool wet = p.At.Y < WorldWater.Height;
            p.Velocity.Y -= Gravity * (wet ? Sink : 1) * dt;
            if (wet) p.Velocity *= MathF.Exp(-WaterDrag * dt);
            p.At += p.Velocity * dt;
            p.Turn = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(p.Axis, p.Spin * dt) * p.Turn);
            if (p.At.Y - p.Radius >= ground || p.Velocity.Y >= 0) return;

            p.At.Y = ground + p.Radius;
            float back = -p.Velocity.Y * Bounce;
            p.Velocity = new Vector3(p.Velocity.X * Keep, back, p.Velocity.Z * Keep);
            p.Spin *= Keep;
            if (back < Rest) (p.Down, p.Velocity.Y) = (true, 0);
            return;
        }

        float speed = p.Velocity.Length(), slower = MathF.Max(0, speed - Slide * dt);
        p.Velocity = speed > 1e-3f ? p.Velocity * (slower / speed) : Vector3.Zero;
        p.At += p.Velocity * dt;

        var flat = Vector3.Transform(p.Flat, p.Turn);
        var up = p.Upright || flat.Y >= 0 ? Vector3.UnitY : -Vector3.UnitY;
        var lever = Vector3.Cross(flat, up);
        // Upside down (an upright piece only) there is no lever: it turns over about any level axis.
        float off = MathF.Acos(Math.Clamp(Vector3.Dot(flat, up), -1, 1)), step = MathF.Min(off, MathF.Max(off, 0.2f) * Tip * dt);
        if (off > 1e-3f)
        {
            var about = lever.LengthSquared() > 1e-6f ? Vector3.Normalize(lever) : Vector3.UnitX;
            p.Turn = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(about, step) * p.Turn);
        }

        // Its middle's height between bouncing as a ball and lying on its flat side.
        float lying = 1 - MathF.Min(1, (off - step) / (MathF.PI / 2));
        p.At.Y = floor.At(p.At.X, p.At.Z) + p.Radius + (p.Lying - p.Radius) * lying;
        p.Still = slower <= 0 && off - step <= 1e-3f;
    }

    internal void Clear() => _wrecks.Clear();

    static float Between(Random rng, float least, float most) => least + (most - least) * rng.NextSingle();
}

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
