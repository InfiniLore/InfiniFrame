// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame.WebServer;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed record TunnelFrameHeader(
    string Type,
    string Id,
    string? Url = null,
    string[]? Protocols = null,
    string? Protocol = null,
    string? MessageId = null,
    int? FragmentIndex = null,
    string? Opcode = null,
    bool? End = null,
    int? ByteCount = null,
    int? Code = null,
    string? Reason = null,
    bool? WasClean = null
);
