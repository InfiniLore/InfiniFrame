// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame.Security;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class InfiniFrameUriSecurityPolicyHolder(IInfiniFrameUriSecurityPolicy policy) {
    internal InfiniFrameUriSecurityPolicyHolder() : this(InfiniFrameUriSecurityPolicy.Default) {}

    internal IInfiniFrameUriSecurityPolicy Policy { get; set; } = policy;
}
