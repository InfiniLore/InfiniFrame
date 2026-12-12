// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame;
using InfiniFrame.Window.Events;

namespace InfiniTests.InfiniFrame.Shared.Events.TestHelpers;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class TestHasEventsStore : IHasInfiniFrameEventsStore {
    public IInfiniFrameEventsStore EventsStore { get; } = new InfiniFrameEventsStore();
}
