#pragma once
// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
#include <cstdint>
#include <cstddef>

#include "Runtime/Internal/Interop/Types/Basic.h"
#include "Runtime/Internal/Interop/Types/Monitor.h"
#include "Runtime/Internal/Interop/Types/CustomSchemeResponse.h"
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/** @brief Generic parameterless action callback */
using ACTION = void (*)();

/** @brief Generic action with an opaque caller-owned context. */
using ContextAction = void (*)(void* context);

/**
 * @brief Completes a registered native operation exactly once.
 * Strings are borrowed and valid only for the duration of the callback.
 */
using OperationCompletedCallback = void (*)(
    void* context,
    uint64_t operationId,
    int32_t result,
    int32_t nativeCode,
    const char* failureUtf8
    );

/** File dialog completion. Values are borrowed for the callback duration. */
using FileDialogCompletedCallback = void (*)(
    void* context,
    uint64_t operationId,
    int32_t result,
    int32_t valueCount,
    const char** values
    );

/**
 * @brief Called when the WebView receives a message posted from JavaScript via window.chrome.webview.postMessage
 * @param message UTF-8 encoded message string
 * @param origin UTF-8 encoded sender origin URL, or null if unavailable
 */
using WebMessageReceivedCallback = void (*)(const char* message, const char* origin);

/** Byte-message callback; bytes and origin are borrowed for the callback duration. */
using WebMessageBytesReceivedCallback = void (*)(
    const uint8_t* bytes,
    std::size_t byteLength,
    const char* origin
    );

/**
 * @brief Called when a debug/diagnostic event is produced by the platform WebView runtime.
 * @param kind Event kind (Console, ScriptError, Navigation, Network, Process, Runtime)
 * @param message Human-readable message for the event
 * @param level Severity level where available (Debug/Info/Warning/Error)
 * @param uri Related URI where available
 * @param statusCode Status or native code when available, or 0 when unavailable
 * @param timestampUnixMillisecondsUtc UTC timestamp in unix milliseconds
 * @param platformPayload Optional platform-specific payload string (UTF-8)
 */
using DebugEventCallback = void (*)(
    const char* kind,
    const char* message,
    const char* level,
    const char* uri,
    int statusCode,
    int64_t timestampUnixMillisecondsUtc,
    const char* platformPayload
    );

/**
 * @brief Called when the WebView requests a custom-scheme resource.
 * @param request Buffered HTTP request metadata; all pointers are borrowed for the duration of the call
 * @param response Caller-owned, zero-initialized output descriptor
 * @return Non-zero if a response was produced; zero for not found or handler failure
 */
using WebResourceRequestedCallback = int (*)(const CustomSchemeRequest* request, CustomSchemeResponse* response);

/**
 * @brief Called once per monitor during a GetAllMonitors enumeration.
 * @param monitor Pointer to a Monitor describing geometry and DPI scale for one display
 * @return Non-zero to continue enumeration, zero to stop
 */
using GetAllMonitorsCallback = int (*)(const Monitor* monitor);

/**
 * @brief Called when the window is resized.
 * @param width New client-area width in pixels
 * @param height New client-area height in pixels
 */
using ResizedCallback = void (*)(int width, int height);

/** @brief Called when the window is maximized */
using MaximizedCallback = void (*)();

/** @brief Called when the window is restored from a maximized or minimized state */
using RestoredCallback = void (*)();

/** @brief Called when the window is minimized */
using MinimizedCallback = void (*)();

/**
 * @brief Called when the window is moved.
 * @param x New left edge in screen pixels
 * @param y New top edge in screen pixels
 */
using MovedCallback = void (*)(int x, int y);

/**
 * @brief Called when the user attempts to close the window.
 * @return true to cancel closing, false to allow the window to close
 */
using ClosingCallback = bool (*)();

/** @brief Called when the window is closed */
using ClosedCallback = void (*)();

/** @brief Called when the window gains keyboard focus */
using FocusInCallback = void (*)();

/** @brief Called when the window loses keyboard focus */
using FocusOutCallback = void (*)();

/**
 * @brief Called when navigation is starting, allowing cancellation.
 * @param url Platform-native URL (UTF-8); borrowed for the duration of the call
 * @param isUserInitiated Non-zero if the navigation was initiated by the user (e.g. link click)
 * @param isRedirect Non-zero if the navigation is the result of a redirect
 * @param isMainFrame Non-zero if the navigation is in the main frame
 * @return 0 to allow navigation, 1 to cancel
 */
using NavigationStartingCallback = int (*)(const char* url, int isUserInitiated, int isRedirect, int isMainFrame);

/**
 * @brief Called when files are dropped onto the window.
 * @param paths Array of file path strings (UTF-8)
 * @param count Number of file paths
 * @param x Screen X coordinate of drop location
 * @param y Screen Y coordinate of drop location
 */
using FileDroppedCallback = void (*)(const char** paths, int count, int x, int y);
