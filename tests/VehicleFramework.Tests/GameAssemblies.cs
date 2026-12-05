using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace VehicleFramework.Tests;

/// <summary>
/// The engine's assemblies are references only (the game supplies them at run time), so the tests load them, and whatever they need in
/// turn, from the game's folder the build was made against.
/// </summary>
static class GameAssemblies
{
    /// <summary>
    /// The folder with the engine's built assemblies.
    /// </summary>
    public static string Folder { get; } = Metadata("MeitouGameDir");

    /// <summary>
    /// The repository's root (for tests that read the sources or the mod's data files).
    /// </summary>
    public static string RepoRoot { get; } = Path.GetFullPath(Metadata("RepoRoot"));

    [ModuleInitializer]
    internal static void Install() =>
        AssemblyLoadContext.Default.Resolving += (context, name) =>
            Path.Combine(Folder, name.Name + ".dll") is var path && File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;

    static string Metadata(string key) =>
        typeof(GameAssemblies).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == key).Value!;
}
