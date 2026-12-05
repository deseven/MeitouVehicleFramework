namespace VehicleFramework.Display;

/// <summary>
/// The switch over the vehicles' test tools (README.md "Agent commands", vehicle-debug): the test keys, the spawn, the recover by
/// command, the cheats and the vehicle command's tests. On at every start for now (the user's choice), not saved.
/// </summary>
static class VehicleDebug
{
    internal static bool On { get; private set; } = true;

    /// <summary>
    /// Whether a test tool may run; a command's refusal when not.
    /// </summary>
    internal static bool Allowed() => On ? true : throw new ArgumentException("vehicle-debug is off");

    /// <summary>
    /// The console's vehicle-debug: on, off, or what it is.
    /// </summary>
    internal static string Set(string word)
    {
        On = word switch
        {
            "on" => true,
            "off" => false,
            "" => On,
            _ => throw new ArgumentException("usage: vehicle-debug [on|off]"),
        };
        return "vehicle-debug " + (On ? "on" : "off");
    }
}
