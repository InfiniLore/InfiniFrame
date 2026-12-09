#pragma once

#include <cstddef>
#include <cstdint>

/** Version 2 custom-scheme response body kinds. Kind 2 remains reserved for future streaming. */
enum class CustomSchemeBodyKind : uint32_t {
    Buffered = 1,
    Stream = 2
};

using ReleaseCustomSchemeResponseCallback = void (*)(void* ownerContext);

/** Borrowed request header entry. Its strings are valid only during the callback. */
struct CustomSchemeHeader {
    const char* NameUtf8;
    const char* ValueUtf8;
};

/** Borrowed buffered request metadata shared with the managed ABI. */
struct CustomSchemeRequest {
    static constexpr uint32_t CurrentAbiVersion = 1;
    static constexpr uint32_t MaxHeaderCount = 128;
    static constexpr uint32_t MaxHeaderBytes = 32 * 1024;
    static constexpr uint64_t MaxBodyBytes = 16ULL * 1024ULL * 1024ULL;

    uint32_t StructSize;
    uint32_t AbiVersion;
    const char* UriUtf8;
    const char* MethodUtf8;
    const CustomSchemeHeader* Headers;
    uint32_t HeaderCount;
    const uint8_t* Body;
    uint64_t BodyLength;
};

/** Versioned response descriptor shared with the managed ABI. */
struct CustomSchemeResponse {
    static constexpr uint32_t CurrentAbiVersion = 2;
    static constexpr uint64_t MaxBufferedBodyBytes = 256ULL * 1024ULL * 1024ULL;

    uint32_t StructSize;
    uint32_t AbiVersion;
    uint32_t StatusCode;
    uint32_t BodyKind;
    uint64_t ContentLength;
    const uint8_t* Body;
    const char* ContentTypeUtf8;
    void* OwnerContext;
    ReleaseCustomSchemeResponseCallback Release;
    const char* ReasonPhraseUtf8;
    const char* HeadersUtf8;
};

static_assert(
    sizeof(uintptr_t) != 8 || sizeof(CustomSchemeRequest) == 56,
    "Unexpected 64-bit request ABI layout");
static_assert(
    sizeof(uintptr_t) != 8 || offsetof(CustomSchemeRequest, Body) == 40,
    "Unexpected 64-bit request body offset");
static_assert(
    sizeof(uintptr_t) != 8 || sizeof(CustomSchemeHeader) == 16,
    "Unexpected 64-bit request header layout");
static_assert(
    sizeof(uintptr_t) != 8 || sizeof(CustomSchemeResponse) == 72,
    "Unexpected 64-bit response ABI layout");
