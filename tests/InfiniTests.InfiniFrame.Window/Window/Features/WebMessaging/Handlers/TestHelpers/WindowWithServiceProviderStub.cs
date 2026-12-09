// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame;
using InfiniFrame.NativeBridge.NativeHandles;

namespace InfiniTests.InfiniFrame.Window.Features.WebMessaging.Handlers.TestHelpers;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>Minimal window stub that provides only the service provider needed by the handler.</summary>
internal sealed class WindowWithServiceProviderStub(IServiceProvider serviceProvider) : IInfiniFrameWindow {
    private static IInfiniFrameWindowFeatures CreateFeatures() {
        Mock<IInfiniFrameWindowFeatures> features = MockFactory.CreateFeaturesMock();
        features.WebMessaging.Returns(MockFactory.CreateWebMessagingMock().Object);
        return features.Object;
    }

    IServiceProvider IInfiniFrameWindow.ServiceProvider => serviceProvider;
    IInfiniFrameEvents IInfiniFrameWindow.Events => throw new NotSupportedException();
    IInfiniFrameEventsStore IHasInfiniFrameEventsStore.EventsStore => throw new NotSupportedException();
    IDebuggingInfiniFrameWindowFeature IInfiniFrameWindow.Debugging => throw new NotSupportedException();
    IInfiniFrameWindowConfiguration IInfiniFrameWindow.Configuration => throw new NotSupportedException();
    IInfiniFrameWindowFeatures IInfiniFrameWindow.Features { get; } = CreateFeatures();
    IntPtr IInfiniFrameWindow.MainProgramHandle => IntPtr.Zero;
    InfiniFrameWindowLifecycleState IInfiniFrameWindow.LifecycleState => InfiniFrameWindowLifecycleState.Running;
    IntPtr IInfiniFrameWindow.WindowHandle => IntPtr.Zero;
    int IInfiniFrameWindow.ManagedThreadId => Environment.CurrentManagedThreadId;
    Guid IInfiniFrameWindow.Id => Guid.NewGuid();
    NativeHandleLease INativeWindowHandleOwner.AcquireNativeHandle(NativeHandleAccess access) => throw new NotSupportedException();
    void IInfiniFrameWindow.BeginInitialization() => throw new NotSupportedException();
    void IInfiniFrameWindow.AssignNativeHandle(IntPtr handle) => throw new NotSupportedException();
    void IInfiniFrameWindow.MarkReady() => throw new NotSupportedException();
    bool IInfiniFrameWindow.RequestClose() => throw new NotSupportedException();
    void IInfiniFrameWindow.CancelCloseRequest() => throw new NotSupportedException();
    void IInfiniFrameWindow.MarkNativeClosed() => throw new NotSupportedException();
    void IInfiniFrameWindow.MarkTeardownPending() => throw new NotSupportedException();
    void IInfiniFrameWindow.MarkTeardownComplete() => throw new NotSupportedException();
    void IInfiniFrameWindow.MarkNativeHandleReleased() => throw new NotSupportedException();
    void IInfiniFrameWindow.MarkDisposed() => throw new NotSupportedException();
    void IInfiniFrameWindow.ReleaseNativeHandle() => throw new NotSupportedException();
    void IInfiniFrameWindow.SetManagedThreadId(int managedThreadId) => throw new NotSupportedException();
}
