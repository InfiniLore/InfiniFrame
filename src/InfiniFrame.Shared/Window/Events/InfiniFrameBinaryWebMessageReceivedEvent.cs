// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------

/// <summary>Represents arbitrary bytes received from the browser control.</summary>
/// <param name="Message">An owned byte array that handlers may retain. Handlers for a delivery share this array.</param>
/// <param name="Origin">The browser origin, if supplied by the platform adapter.</param>
public readonly record struct InfiniFrameBinaryWebMessageReceivedEvent(byte[] Message, string? Origin);
