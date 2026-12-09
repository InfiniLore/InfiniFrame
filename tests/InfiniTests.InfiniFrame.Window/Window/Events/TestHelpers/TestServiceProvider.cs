// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniTests.InfiniFrame.Window.Events.TestHelpers;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class TestServiceProvider : IServiceProvider {
    private readonly Dictionary<Type, object> _services;

    internal TestServiceProvider(params object[] services) {
        _services = services.ToDictionary(
            keySelector: static service => service.GetType(),
            elementSelector: static service => service
        );
    }

    public object? GetService(Type serviceType)
        => _services.TryGetValue(serviceType, out object? service) ? service : null;
}
