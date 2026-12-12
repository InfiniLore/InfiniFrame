#pragma once
// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
#include <algorithm>
#include <string>
#include <string_view>
#include <cstddef>
#include <cstring>
#include <utility>
#include <vector>

#include "Runtime/Internal/Interop/Types/CustomSchemeResponse.h"
// ---------------------------------------------------------------------------------------------------------------------
// Cross-platform response validation and header helpers for custom schemes.
//
// Each platform's WebView has its own response API (ICoreWebView2WebResourceResponse on
// Windows, webkit_uri_scheme_request_finish on Linux, WKURLSchemeTask on macOS), but the
// bounded response metadata and same-origin helper are shared. Managed callback responses
// apply their configured origin policy before these native APIs receive the headers.
//
// Usage:
//   auto headers = infiniframe::BuildCustomSchemeResponseHeaders<wchar_t>(contentType, uri, origin);
// ---------------------------------------------------------------------------------------------------------------------
namespace infiniframe {
    static constexpr std::size_t MaxCustomSchemeContentTypeBytes = 1024;
    static constexpr std::size_t MaxCustomSchemeReasonPhraseBytes = 1024;
    static constexpr std::size_t MaxCustomSchemeResponseHeadersBytes = 32768;
    static constexpr std::size_t MaxCustomSchemeRequestHeaders = 128;

    inline bool IsValidCustomSchemeHeaderName(std::string_view name) {
        if (name.empty())
            return false;
        for (const unsigned char character : name) {
            const bool alphaNumeric = (character >= 'A' && character <= 'Z')
                || (character >= 'a' && character <= 'z')
                || (character >= '0' && character <= '9');
            const bool punctuation = character == '!' || character == '#' || character == '$'
                || character == '%' || character == '&' || character == '\'' || character == '*'
                || character == '+' || character == '-' || character == '.' || character == '^'
                || character == '_' || character == '`' || character == '|' || character == '~';
            if (!alphaNumeric && !punctuation)
                return false;
        }
        return true;
    }

    inline bool IsValidCustomSchemeHeaderValue(std::string_view value) {
        for (const unsigned char character : value) {
            if ((character < 0x20 && character != '\t') || character == 0x7f)
                return false;
        }
        return true;
    }

    inline bool IsValidCustomSchemeField(const char* value, std::size_t maximumLength) {
        if (value == nullptr)
            return false;
        const auto* terminator = static_cast<const char*>(std::memchr(value, '\0', maximumLength + 1));
        if (terminator == nullptr || terminator == value)
            return false;
        for (const char* current = value; current != terminator; ++current) {
            const auto character = static_cast<unsigned char>(*current);
            if (character < 0x20 || character == 0x7f)
                return false;
        }
        return true;
    }

    inline std::vector<std::pair<std::string, std::string>> ParseCustomSchemeResponseHeaders(
        std::string_view headerBlock
    ) {
        std::vector<std::pair<std::string, std::string>> result;
        if (headerBlock.size() > MaxCustomSchemeResponseHeadersBytes)
            return result;

        std::size_t lineStart = 0;
        while (lineStart < headerBlock.size()) {
            std::size_t lineEnd = headerBlock.find("\r\n", lineStart);
            if (lineEnd == std::string_view::npos)
                lineEnd = headerBlock.size();
            std::string_view line = headerBlock.substr(lineStart, lineEnd - lineStart);
            std::size_t separator = line.find(':');
            if (separator == std::string_view::npos || separator == 0)
                return {};
            std::string name(line.substr(0, separator));
            std::size_t valueStart = separator + 1;
            if (valueStart < line.size() && line[valueStart] == ' ')
                valueStart++;
            std::string value(line.substr(valueStart));
            if (name.size() > 1024 || value.size() > MaxCustomSchemeResponseHeadersBytes ||
                !IsValidCustomSchemeHeaderName(name) || !IsValidCustomSchemeHeaderValue(value))
                return {};
            result.emplace_back(std::move(name), std::move(value));
            if (result.size() > MaxCustomSchemeRequestHeaders)
                return {};
            lineStart = lineEnd + (lineEnd < headerBlock.size() ? 2 : 0);
        }

        return result;
    }

    /** Calls the producer-provided release function exactly once on every native exit path. */
    class CustomSchemeResponseLease final {
        public:
        explicit CustomSchemeResponseLease(CustomSchemeResponse& response) noexcept :
            _response(response) {}

        CustomSchemeResponseLease(const CustomSchemeResponseLease&) = delete;
        CustomSchemeResponseLease& operator=(const CustomSchemeResponseLease&) = delete;

        ~CustomSchemeResponseLease() {
            if (_ownsResponse && _response.OwnerContext != nullptr && _response.Release != nullptr) {
                _response.Release(_response.OwnerContext);
                _response.OwnerContext = nullptr;
            }
        }

        void TransferOwnership() noexcept {
            _ownsResponse = false;
        }

        private:
        CustomSchemeResponse& _response;
        bool _ownsResponse = true;
    };

    /** Validate the complete v2 buffered response before dereferencing producer-owned pointers. */
    inline bool IsValidBufferedCustomSchemeResponse(const CustomSchemeResponse& response) noexcept {
        constexpr std::size_t requiredSize = sizeof(CustomSchemeResponse);
        if (response.StructSize < requiredSize ||
            response.AbiVersion != CustomSchemeResponse::CurrentAbiVersion ||
            response.BodyKind != static_cast<uint32_t>(CustomSchemeBodyKind::Buffered) ||
            response.StatusCode < 100 || response.StatusCode > 599 ||
            response.ContentLength > CustomSchemeResponse::MaxBufferedBodyBytes ||
            (response.ContentLength != 0 && response.Body == nullptr) ||
            response.ContentTypeUtf8 == nullptr ||
            response.ReasonPhraseUtf8 == nullptr ||
            response.HeadersUtf8 == nullptr ||
            response.OwnerContext == nullptr || response.Release == nullptr) {
            return false;
        }

        return IsValidCustomSchemeField(response.ContentTypeUtf8, MaxCustomSchemeContentTypeBytes)
            && IsValidCustomSchemeField(response.ReasonPhraseUtf8, MaxCustomSchemeReasonPhraseBytes)
            && std::memchr(response.HeadersUtf8, '\0', MaxCustomSchemeResponseHeadersBytes + 1) != nullptr;
    }

    inline bool IsValidStreamingCustomSchemeResponse(const CustomSchemeResponse& response) noexcept {
        constexpr std::size_t requiredSize = sizeof(CustomSchemeResponse);
        if (response.StructSize < requiredSize
            || response.AbiVersion != CustomSchemeResponse::CurrentAbiVersion
            || response.BodyKind != static_cast<uint32_t>(CustomSchemeBodyKind::Stream)
            || response.Body != nullptr
            || response.StatusCode < 100
            || response.StatusCode > 599
            || response.ContentTypeUtf8 == nullptr
            || response.ReasonPhraseUtf8 == nullptr
            || response.HeadersUtf8 == nullptr
            || response.OwnerContext == nullptr
            || response.Release == nullptr
            || response.ReadBody == nullptr)
            return false;

        return IsValidCustomSchemeField(response.ContentTypeUtf8, MaxCustomSchemeContentTypeBytes)
            && IsValidCustomSchemeField(response.ReasonPhraseUtf8, MaxCustomSchemeReasonPhraseBytes)
            && std::memchr(response.HeadersUtf8, '\0', MaxCustomSchemeResponseHeadersBytes + 1) != nullptr;
    }

    inline bool IsValidCustomSchemeResponse(const CustomSchemeResponse& response) noexcept {
        if (response.BodyKind == static_cast<uint32_t>(CustomSchemeBodyKind::Buffered))
            return IsValidBufferedCustomSchemeResponse(response);
        if (response.BodyKind == static_cast<uint32_t>(CustomSchemeBodyKind::Stream))
            return IsValidStreamingCustomSchemeResponse(response);
        return false;
    }

    template <typename CharT>
    struct SchemeResponseTraits;

    template <>
    struct SchemeResponseTraits<char> {
        static constexpr auto ContentTypePrefix = "Content-Type: ";
        static constexpr auto CrLf = "\r\n";
        static constexpr auto AllowOriginPrefix = "Access-Control-Allow-Origin: ";
        static constexpr auto AllowCredentials = "Access-Control-Allow-Credentials: true";
        static constexpr auto VaryOrigin = "Vary: Origin";
    };

    template <>
    struct SchemeResponseTraits<wchar_t> {
        static constexpr auto ContentTypePrefix = L"Content-Type: ";
        static constexpr auto CrLf = L"\r\n";
        static constexpr auto AllowOriginPrefix = L"Access-Control-Allow-Origin: ";
        static constexpr auto AllowCredentials = L"Access-Control-Allow-Credentials: true";
        static constexpr auto VaryOrigin = L"Vary: Origin";
    };

    template <typename CharT>
    struct ParsedOrigin {
        std::basic_string<CharT> Scheme;
        std::basic_string<CharT> Host;
        std::basic_string<CharT> Port;
        bool Valid = false;
    };

    template <typename CharT>
    ParsedOrigin<CharT> ParseOrigin(const std::basic_string<CharT>& value) {
        ParsedOrigin<CharT> result;
        const auto delimiter = value.find(
            std::basic_string<CharT>{static_cast<CharT>(':'), static_cast<CharT>('/'), static_cast<CharT>('/')});
        if (delimiter == std::basic_string<CharT>::npos || delimiter == 0)
            return result;

        const auto authorityStart = delimiter + 3;
        auto authorityEnd = value.find_first_of(
            std::basic_string<CharT>{static_cast<CharT>('/'), static_cast<CharT>('?'), static_cast<CharT>('#')},
            authorityStart);
        if (authorityEnd == std::basic_string<CharT>::npos)
            authorityEnd = value.size();
        if (authorityEnd == authorityStart)
            return result;

        auto authority = value.substr(authorityStart, authorityEnd - authorityStart);
        if (authority.find(static_cast<CharT>('@')) != std::basic_string<CharT>::npos)
            return result;
        auto portSeparator = authority.rfind(static_cast<CharT>(':'));
        if (portSeparator != std::basic_string<CharT>::npos) {
            result.Host = authority.substr(0, portSeparator);
            result.Port = authority.substr(portSeparator + 1);
            if (result.Port.empty())
                return result;
        } else {
            result.Host = authority;
        }
        if (result.Host.empty())
            return result;

        result.Scheme = value.substr(0, delimiter);
        auto lower = [](CharT character) {
            return character >= static_cast<CharT>('A') && character <= static_cast<CharT>('Z')
                ? static_cast<CharT>(character + (static_cast<CharT>('a') - static_cast<CharT>('A')))
                : character;
        };
        std::transform(result.Scheme.begin(), result.Scheme.end(), result.Scheme.begin(), lower);
        std::transform(result.Host.begin(), result.Host.end(), result.Host.begin(), lower);
        if (result.Port.empty()) {
            if (result.Scheme == std::basic_string<CharT>{static_cast<CharT>('h'), static_cast<CharT>('t'),
                                                          static_cast<CharT>('t'), static_cast<CharT>('p')})
                result.Port = std::basic_string<CharT>{static_cast<CharT>('8'), static_cast<CharT>('0')};
            else if (result.Scheme == std::basic_string<CharT>{static_cast<CharT>('h'), static_cast<CharT>('t'),
                                                               static_cast<CharT>('t'), static_cast<CharT>('p'),
                                                               static_cast<CharT>('s')})
                result.Port = std::basic_string<CharT>{static_cast<CharT>('4'), static_cast<CharT>('4'),
                                                       static_cast<CharT>('3')};
        }
        result.Valid = true;
        return result;
    }

    template <typename CharT>
    bool IsSameOrigin(const std::basic_string<CharT>& left, const std::basic_string<CharT>& right) {
        auto leftOrigin = ParseOrigin(left);
        auto rightOrigin = ParseOrigin(right);
        return leftOrigin.Valid && rightOrigin.Valid &&
            leftOrigin.Scheme == rightOrigin.Scheme &&
            leftOrigin.Host == rightOrigin.Host &&
            leftOrigin.Port == rightOrigin.Port;
    }

    template <typename CharT>
    std::basic_string<CharT> BuildCustomSchemeResponseHeaders(
        const std::basic_string<CharT>& contentType,
        const std::basic_string<CharT>& resourceUri,
        const std::basic_string<CharT>& requestOrigin,
        const std::basic_string<CharT>& additionalHeaders = {},
        const bool addSameOriginCors = true
        ) {
        using T = SchemeResponseTraits<CharT>;
        std::basic_string<CharT> h;
        h += T::ContentTypePrefix;
        h += contentType;
        if (!additionalHeaders.empty()) {
            h += T::CrLf;
            h += additionalHeaders;
        }
        if (addSameOriginCors && IsSameOrigin(resourceUri, requestOrigin)) {
            h += T::CrLf;
            h += T::AllowOriginPrefix;
            h += requestOrigin;
            h += T::CrLf;
            h += T::AllowCredentials;
            h += T::CrLf;
            h += T::VaryOrigin;
        }
        return h;
    }
}
