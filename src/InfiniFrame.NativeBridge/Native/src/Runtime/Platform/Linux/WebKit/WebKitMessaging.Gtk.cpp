// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
#include "Runtime/Platform/Linux/Core/GtkCallbackGuard.h"
#include "Runtime/Internal/Window/CommonWindowState.h"
#include <cmath>
#include <vector>
#include "Runtime/Internal/Interop/Types/Basic.h"
#include "Runtime/Internal/Interop/Types/Callbacks.h"
#include "Runtime/Platform/Linux/WebKit/WebKit.Gtk.Internal.h"
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
namespace gtk_webkit {
    struct GFreeGuard {
        const char* value = nullptr;

        explicit GFreeGuard(const char* initialValue = nullptr) :
            value(initialValue) {}

        ~GFreeGuard() {
            if (value != nullptr)
                g_free(const_cast<char*>(value));
        }

        GFreeGuard(const GFreeGuard&) = delete;
        GFreeGuard& operator=(const GFreeGuard&) = delete;
    };

    struct GObjectGuard {
        gpointer value = nullptr;

        explicit GObjectGuard(const gpointer initialValue = nullptr) :
            value(initialValue) {}

        ~GObjectGuard() {
            if (value != nullptr)
                g_object_unref(value);
        }

        GObjectGuard(const GObjectGuard&) = delete;
        GObjectGuard& operator=(const GObjectGuard&) = delete;
    };

    void HandleWebMessage(
        WebKitUserContentManager* contentManager,
        JSCValue* jsValue,
        const gpointer userData
        ) {
        infiniframe::linux_gtk::RunGtkCallbackNoThrow(
            "script-message-received", [&] {
                (void)contentManager;
                // WebKitGTK 6.0 delivers the message payload as a JSCValue directly
                // (WebKitJavascriptResult was removed).
                if (jsValue == nullptr) {
                    g_warning("[InfiniFrame/Linux] Rejected a null WebKit message.");
                    return;
                }

                auto* common = static_cast<CommonWindowState*>(userData);
                if (common == nullptr) return;

                JSCContext* context = jsc_value_get_context(jsValue);
                if (context == nullptr) return;

                GFreeGuard originValue;
                GObjectGuard locationValue(jsc_context_evaluate(context, "window.location.href", -1));
                if (locationValue.value != nullptr && jsc_value_is_string(JSC_VALUE(locationValue.value)))
                    originValue.value = jsc_value_to_string(JSC_VALUE(locationValue.value));

                if (jsc_value_is_array_buffer(jsValue) || jsc_value_is_typed_array(jsValue)) {
                    const gsize byteLength = jsc_value_is_array_buffer(jsValue)
                        ? jsc_value_array_buffer_get_size(jsValue)
                        : jsc_value_typed_array_get_size(jsValue);
                    gpointer data = jsc_value_is_array_buffer(jsValue)
                        ? jsc_value_array_buffer_get_data(jsValue, nullptr)
                        : jsc_value_typed_array_get_data(jsValue, nullptr);
                    if (data == nullptr && byteLength != 0) return;
                    if (common->_webMessageBytesReceivedCallback != nullptr)
                        common->_webMessageBytesReceivedCallback(
                            static_cast<const uint8_t*>(data),
                            byteLength,
                            originValue.value
                        );
                    return;
                }

                // WKWebView exposes property-list dictionaries/arrays rather than
                // ArrayBuffers. Accept its marked data array without string conversion.
                GObjectGuard markedArray;
                JSCValue* byteArrayValue = jsValue;
                if (jsc_value_is_object(jsValue)) {
                    GObjectGuard marker(jsc_value_object_get_property(jsValue, "__infiniframeBinaryV1"));
                    if (marker.value != nullptr
                        && jsc_value_is_boolean(JSC_VALUE(marker.value))
                        && jsc_value_to_boolean(JSC_VALUE(marker.value))) {
                        markedArray.value = jsc_value_object_get_property(jsValue, "bytes");
                        byteArrayValue = JSC_VALUE(markedArray.value);
                    }
                }
                if (byteArrayValue != nullptr && jsc_value_is_array(byteArrayValue)) {
                    GObjectGuard lengthValue(jsc_value_object_get_property(byteArrayValue, "length"));
                    if (lengthValue.value == nullptr || !jsc_value_is_number(JSC_VALUE(lengthValue.value)))
                        return;
                    const double lengthNumber = jsc_value_to_double(JSC_VALUE(lengthValue.value));
                    if (!std::isfinite(lengthNumber) || lengthNumber < 0 || lengthNumber > 64.0 * 1024.0 * 1024.0
                        || lengthNumber != static_cast<gsize>(lengthNumber))
                        return;
                    const auto length = static_cast<gsize>(lengthNumber);
                    std::vector<uint8_t> bytes;
                    bytes.reserve(length);
                    for (gsize index = 0; index < length; index++) {
                        GObjectGuard item(jsc_value_object_get_property_at_index(byteArrayValue, index));
                        if (item.value == nullptr || !jsc_value_is_number(JSC_VALUE(item.value))) return;
                        const double number = jsc_value_to_double(JSC_VALUE(item.value));
                        if (!std::isfinite(number) || number < 0 || number > 255 || std::floor(number) != number)
                            return;
                        const auto value = static_cast<uint8_t>(number);
                        bytes.push_back(static_cast<uint8_t>(value));
                    }
                    if (common->_webMessageBytesReceivedCallback != nullptr)
                        common->_webMessageBytesReceivedCallback(
                            bytes.data(),
                            bytes.size(),
                            originValue.value
                        );
                    return;
                }

                if (!jsc_value_is_string(jsValue)) {
                    g_warning(
                        "[InfiniFrame/Linux] Rejected a non-string WebKit message before managed parsing. "
                        "Use the typed byte API or a serialized envelope.");
                    return;
                }

                GFreeGuard strValue(jsc_value_to_string(jsValue));
                if (common->_webMessageReceivedCallback != nullptr)
                    common->_webMessageReceivedCallback(strValue.value, originValue.value);
            });
    }
}
