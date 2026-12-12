#pragma once

#include <cstddef>
#include <cstdint>

/** Version 3 custom-scheme response body kinds. */
enum class CustomSchemeBodyKind : uint32_t {
    Buffered = 1,
    Stream = 2
};

using ReleaseCustomSchemeResponseCallback = void (*)(void* ownerContext);
using ReadCustomSchemeResponseCallback = int (*)(
    void* ownerContext,
    uint8_t* destination,
    uint64_t capacity,
    uint64_t* bytesRead);
using ReadCustomSchemeRequestCallback = int (*)(
    void* bodyContext,
    uint8_t* destination,
    uint64_t capacity,
    uint64_t* bytesRead);

/** Borrowed request header entry. Its strings are valid only during the callback. */
struct CustomSchemeHeader {
    const char* NameUtf8;
    const char* ValueUtf8;
};

/** Borrowed buffered request metadata shared with the managed ABI. */
struct CustomSchemeRequest {
    static constexpr uint32_t CurrentAbiVersion = 2;
    static constexpr uint32_t MaxHeaderCount = 128;
    static constexpr uint32_t MaxHeaderBytes = 32 * 1024;
    static constexpr uint64_t UnknownBodyLength = UINT64_MAX;

    uint32_t StructSize;
    uint32_t AbiVersion;
    const char* UriUtf8;
    const char* MethodUtf8;
    const CustomSchemeHeader* Headers;
    uint32_t HeaderCount;
    const uint8_t* Body;
    uint64_t BodyLength;
    ReadCustomSchemeRequestCallback ReadBody;
    void* BodyContext;
};

/** Versioned response descriptor shared with the managed ABI. */
struct CustomSchemeResponse {
    static constexpr uint32_t CurrentAbiVersion = 3;
    static constexpr uint64_t MaxBufferedBodyBytes = 256ULL * 1024ULL * 1024ULL;
    static constexpr uint64_t UnknownContentLength = UINT64_MAX;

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
    ReadCustomSchemeResponseCallback ReadBody;
};

static_assert(
    sizeof(uintptr_t) != 8 || sizeof(CustomSchemeRequest) == 72,
    "Unexpected 64-bit request ABI layout");
static_assert(
    sizeof(uintptr_t) != 8 || offsetof(CustomSchemeRequest, Body) == 40,
    "Unexpected 64-bit request body offset");
static_assert(
    sizeof(uintptr_t) != 8 || offsetof(CustomSchemeRequest, ReadBody) == 56,
    "Unexpected 64-bit request reader offset");
static_assert(
    sizeof(uintptr_t) != 8 || sizeof(CustomSchemeHeader) == 16,
    "Unexpected 64-bit request header layout");
static_assert(
    sizeof(uintptr_t) != 8 || sizeof(CustomSchemeResponse) == 80,
    "Unexpected 64-bit response ABI layout");
static_assert(
    sizeof(uintptr_t) != 8 || offsetof(CustomSchemeResponse, ReadBody) == 72,
    "Unexpected 64-bit response reader offset");
