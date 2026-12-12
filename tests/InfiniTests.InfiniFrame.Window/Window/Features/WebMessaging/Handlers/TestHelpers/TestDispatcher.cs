// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Text.Json;
using InfiniFrame;
using InfiniFrame.Window.Features.WebMessaging.Handlers;

namespace InfiniTests.InfiniFrame.Window.Features.WebMessaging.Handlers.TestHelpers;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class TestDispatcher : WindowFeatureWebMessageDispatcherBase<object> {
    public override string FeatureName => "test";

    protected override object SelectFeature(IInfiniFrameWindowFeatures features) => new object();

    internal static T TestRequired<T>(JsonElement? args, string name) => Required<T>(args, name);
    internal static T TestArg<T>(JsonElement? args, string name, T fallback) => Arg(args, name, fallback);
}
