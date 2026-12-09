// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using FluentValidation;
using InfiniFrame;
using InfiniFrame.BlazorWebView;
using InfiniFrame.NativeBridge.Delegates;
using InfiniFrame.NativeBridge.Parameters.Window;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace InfiniTests;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public static class MockFactory {
    public static Mock<IInfiniFrameWindow> CreateWindowMock() => IInfiniFrameWindow.Mock();
    public static Mock<IInfiniFrameWindowFeatures> CreateFeaturesMock() => IInfiniFrameWindowFeatures.Mock();
    public static Mock<IWebMessagingInfiniFrameWindowFeature> CreateWebMessagingMock() {
        Mock<IWebMessagingInfiniFrameWindowFeature> mock = IWebMessagingInfiniFrameWindowFeature.Mock();
        mock.MaximumMessageSizeBytes.Returns(WebMessageSizeLimits.DefaultSizeBytes);
        return mock;
    }
    public static Mock<ILifecycleInfiniFrameWindowFeature> CreateLifecycleMock() => ILifecycleInfiniFrameWindowFeature.Mock();
    public static Mock<IBrowserInfiniFrameWindowFeature> CreateBrowserMock() => IBrowserInfiniFrameWindowFeature.Mock();
    public static Mock<IDebuggingInfiniFrameWindowFeature> CreateDebuggingMock() => IDebuggingInfiniFrameWindowFeature.Mock();
    public static Mock<IDecorationsInfiniFrameWindowFeature> CreateDecorationsMock() => IDecorationsInfiniFrameWindowFeature.Mock();
    public static Mock<IFilePickerDialogsInfiniFrameWindowFeature> CreateFilePickerDialogsMock() => IFilePickerDialogsInfiniFrameWindowFeature.Mock();
    public static Mock<IMonitorsInfiniFrameWindowFeature> CreateMonitorsMock() => IMonitorsInfiniFrameWindowFeature.Mock();
    public static Mock<INotificationsInfiniFrameWindowFeature> CreateNotificationsMock() => INotificationsInfiniFrameWindowFeature.Mock();
    public static Mock<IPageNavigationInfiniFrameWindowFeature> CreatePageNavigationMock() => IPageNavigationInfiniFrameWindowFeature.Mock();
    public static Mock<IPositionInfiniFrameWindowFeature> CreatePositionMock() => IPositionInfiniFrameWindowFeature.Mock();
    public static Mock<ISizeInfiniFrameWindowFeature> CreateSizeMock() => ISizeInfiniFrameWindowFeature.Mock();
    public static Mock<IStateInfiniFrameWindowFeature> CreateStateMock() => IStateInfiniFrameWindowFeature.Mock();
    public static Mock<IInvokeInfiniFrameWindowFeature> CreateInvokeMock() => IInvokeInfiniFrameWindowFeature.Mock();
    public static Mock<IInfiniFrameWindowBuilder> CreateWindowBuilderMock() => IInfiniFrameWindowBuilder.Mock();
    public static Mock<IInfiniFrameEvents> CreateEventsMock() => IInfiniFrameEvents.Mock();
    public static Mock<IInfiniFrameEventsStore> CreateEventsStoreMock() => IInfiniFrameEventsStore.Mock();
    public static Mock<IDragDropInfiniFrameWindowFeature> CreateDragDropMock() => IDragDropInfiniFrameWindowFeature.Mock();
    public static Mock<ITaskbarInfiniFrameWindowFeature> CreateTaskbarMock() => ITaskbarInfiniFrameWindowFeature.Mock();
    public static Mock<IMenuInfiniFrameWindowFeature> CreateMenuMock() => IMenuInfiniFrameWindowFeature.Mock();
    public static Mock<IJavaScriptInfiniFrameWindowFeature> CreateJavaScriptMock() => IJavaScriptInfiniFrameWindowFeature.Mock();
    public static Mock<IInfiniFrameWindowConfiguration> CreateWindowConfigurationMock() => IInfiniFrameWindowConfiguration.Mock();
    public static Mock<ILogger<T>> CreateLoggerMock<T>() => Mock.Of<ILogger<T>>();
    public static Mock<Dispatcher> CreateDispatcherMock() => Dispatcher.Mock();
    public static Mock<IInfiniFrameWebViewManager> CreateWebViewManagerMock() => IInfiniFrameWebViewManager.Mock();
    public static Mock<CppReleaseCustomSchemeResponseCallback> CreateReleaseDelegateMock() => Mock.Of<CppReleaseCustomSchemeResponseCallback>();
    public static Mock<IServiceProvider> CreateServiceProviderMock() => IServiceProvider.Mock();
    public static Mock<IDisposable> CreateDisposableMock() => IDisposable.Mock();
    public static Mock<IValidator<InfiniFrameNativeWindowParameters>> CreateValidatorMock() => IValidator<InfiniFrameNativeWindowParameters>.Mock();
}
