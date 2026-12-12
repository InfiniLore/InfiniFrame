// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.CompilerServices;

namespace InfiniFrame.Security;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>
///     Provides a central registry for associating URI security policies with window builders and windows.
/// </summary>
/// <remarks>
///     Policies are stored using <see cref="ConditionalWeakTable{TKey,TValue}" />, which ties the
///     policy lifetime to the GC lifetime of the key. The caller must keep the
///     <see cref="IInfiniFrameWindowBuilder" /> rooted for the entire lifetime of any window created
///     from that builder. If the builder is collected, the associated policy entry is removed.
/// </remarks>
public static class InfiniFrameUriSecurityPolicyRegistry {
    private static readonly ConditionalWeakTable<IInfiniFrameWindowBuilder, InfiniFrameUriSecurityPolicyHolder> BuilderPolicies = new();
    private static readonly ConditionalWeakTable<IInfiniFrameWindow, InfiniFrameUriSecurityPolicyHolder> WindowPolicies = new();

    // -----------------------------------------------------------------------------------------------------------------
    // Methods
    // -----------------------------------------------------------------------------------------------------------------
    /// <summary>
    ///     Gets the current URI security policy for the specified window builder.
    /// </summary>
    /// <param name="builder">The window builder.</param>
    /// <returns>The current <see cref="IInfiniFrameUriSecurityPolicy" /> for the builder.</returns>
    public static IInfiniFrameUriSecurityPolicy GetForBuilder(IInfiniFrameWindowBuilder builder) {
        ArgumentNullException.ThrowIfNull(builder);
        return BuilderPolicies.GetValue(
            builder,
            createValueCallback: static _ => new InfiniFrameUriSecurityPolicyHolder()
        ).Policy;
    }

    /// <summary>
    ///     Configures the URI security policy for the specified window builder using a configuration delegate.
    /// </summary>
    /// <param name="builder">The window builder.</param>
    /// <param name="configure">A delegate that configures the <see cref="InfiniFrameUriSecurityPolicyBuilder" />.</param>
    public static void ConfigureForBuilder(IInfiniFrameWindowBuilder builder, Action<InfiniFrameUriSecurityPolicyBuilder> configure) {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        InfiniFrameUriSecurityPolicyHolder holder = BuilderPolicies.GetValue(
            builder,
            createValueCallback: static _ => new InfiniFrameUriSecurityPolicyHolder()
        );
        lock (holder) {
            var policyBuilder = new InfiniFrameUriSecurityPolicyBuilder(holder.Policy);
            configure(policyBuilder);
            holder.Policy = policyBuilder.Build();
        }
    }

    /// <summary>
    ///     Binds a URI security policy to a specific window instance.
    /// </summary>
    /// <param name="window">The window to bind the policy to.</param>
    /// <param name="policy">The security policy to associate with the window.</param>
    public static void BindToWindow(IInfiniFrameWindow window, IInfiniFrameUriSecurityPolicy policy) {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(policy);

        WindowPolicies.AddOrUpdate(window, new InfiniFrameUriSecurityPolicyHolder(policy));
    }

    /// <summary>
    ///     Gets the URI security policy for the specified window, or the default policy if none is bound.
    /// </summary>
    /// <param name="window">The window whose policy to retrieve.</param>
    /// <returns>The <see cref="IInfiniFrameUriSecurityPolicy" /> associated with the window.</returns>
    public static IInfiniFrameUriSecurityPolicy GetForWindow(IInfiniFrameWindow window) {
        ArgumentNullException.ThrowIfNull(window);
        return WindowPolicies.TryGetValue(window, out InfiniFrameUriSecurityPolicyHolder? holder)
            ? holder.Policy
            : InfiniFrameUriSecurityPolicy.Default;
    }
}
