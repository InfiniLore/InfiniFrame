#pragma once

#include <chrono>
#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <stdexcept>
#include <string_view>
#include <vector>

#include <windows.h>
#include <shlobj.h>
#include <wil/com.h>
#include <WebView2.h>

namespace infiniframe::windows::byte_transport {
inline constexpr std::uint64_t MaximumMessageBytes = 64ull * 1024ull * 1024ull;
inline constexpr std::size_t MaximumConcurrentTransfers = 4;
inline constexpr std::chrono::seconds TransferLifetime{60};
inline constexpr wchar_t RequestPrefix[] = L"__infiniframe:native-bytes:request:v1:";
inline constexpr wchar_t CompletePrefix[] = L"__infiniframe:native-bytes:complete:v1:";
inline constexpr wchar_t FailedPrefix[] = L"__infiniframe:native-bytes:failed:v1:";
inline constexpr wchar_t ReleasePrefix[] = L"__infiniframe:native-bytes:release:v1:";
inline constexpr wchar_t AckPrefix[] = L"__infiniframe:native-bytes:ack:v1:";

inline std::filesystem::path CreateTemporaryFilePath() {
    wil::unique_cotaskmem_string profileDirectory;
    const HRESULT profileResult =
        SHGetKnownFolderPath(FOLDERID_Profile, KF_FLAG_DEFAULT, nullptr, profileDirectory.put());
    if (FAILED(profileResult) || !profileDirectory)
        throw std::runtime_error("Could not locate the current user's profile directory.");
    std::filesystem::path transferDirectory(profileDirectory.get());
    transferDirectory /= L".infiniframe";
    transferDirectory /= L"byte-transport";
    std::error_code directoryError;
    std::filesystem::create_directories(transferDirectory, directoryError);
    if (directoryError)
        throw std::runtime_error("Could not create the native byte-message directory.");
    const DWORD attributes = GetFileAttributesW(transferDirectory.c_str());
    if (attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_HIDDEN) == 0)
        SetFileAttributesW(transferDirectory.c_str(), attributes | FILE_ATTRIBUTE_HIDDEN);

    wchar_t temporaryFile[MAX_PATH] = {};
    if (GetTempFileNameW(transferDirectory.c_str(), L"IFB", 0, temporaryFile) == 0)
        throw std::runtime_error("Could not allocate a native byte-message file.");
    return std::filesystem::path(temporaryFile);
}

inline void DeleteTemporaryFile(const std::filesystem::path& path) noexcept {
    DeleteFileW(path.c_str());
    try {
        std::error_code directoryError;
        const std::filesystem::path transferDirectory = path.parent_path();
        std::filesystem::remove(transferDirectory, directoryError);
        if (directoryError || std::filesystem::exists(transferDirectory, directoryError))
            return;
        std::filesystem::remove(transferDirectory.parent_path(), directoryError);
    } catch (...) {
        // File cleanup must not escape a WebView2 or native teardown callback.
    }
}

inline bool WriteFile(const std::filesystem::path& path, const uint8_t* bytes, std::size_t length) {
    std::ofstream output(path, std::ios::binary | std::ios::trunc);
    if (!output) return false;
    if (length > 0)
        output.write(reinterpret_cast<const char*>(bytes), static_cast<std::streamsize>(length));
    output.flush();
    return output.good();
}

inline bool ResizeFile(const std::filesystem::path& path, std::size_t length) {
    try {
        std::filesystem::resize_file(path, length);
        return true;
    } catch (...) {
        return false;
    }
}

inline bool ReadFile(
    const std::filesystem::path& path,
    std::size_t expectedLength,
    std::vector<uint8_t>& bytes
) {
    std::ifstream input(path, std::ios::binary | std::ios::ate);
    if (!input) return false;
    const std::streamoff size = input.tellg();
    if (size < 0
        || static_cast<std::uint64_t>(size) > MaximumMessageBytes
        || static_cast<std::size_t>(size) != expectedLength)
        return false;
    bytes.resize(expectedLength);
    input.seekg(0, std::ios::beg);
    if (!bytes.empty())
        input.read(reinterpret_cast<char*>(bytes.data()), static_cast<std::streamsize>(bytes.size()));
    return input.good() || input.eof();
}

inline bool CreateFileHandleCollection(
    ICoreWebView2Environment14* environment,
    const std::filesystem::path& path,
    COREWEBVIEW2_FILE_SYSTEM_HANDLE_PERMISSION permission,
    wil::com_ptr<ICoreWebView2FileSystemHandle>& handle,
    wil::com_ptr<ICoreWebView2ObjectCollection>& collection
) {
    if (FAILED(environment->CreateWebFileSystemFileHandle(path.c_str(), permission, &handle)) || !handle)
        return false;
    IUnknown* objects[] = { handle.get() };
    return SUCCEEDED(environment->CreateObjectCollection(1, objects, &collection)) && collection;
}

inline bool IsValidTransferId(std::wstring_view id) {
    if (id.empty() || id.size() > 64) return false;
    for (wchar_t character : id) {
        if (!((character >= L'0' && character <= L'9')
            || (character >= L'a' && character <= L'f')
            || (character >= L'A' && character <= L'F')
            || character == L'-'))
            return false;
    }
    return true;
}

inline bool ParseControlId(std::wstring_view message, std::wstring_view prefix, std::wstring& id) {
    if (!message.starts_with(prefix)) return false;
    const std::wstring_view suffix = message.substr(prefix.size());
    if (!IsValidTransferId(suffix)) return false;
    id.assign(suffix);
    return true;
}

inline bool ParsePageByteRequest(
    std::wstring_view message,
    std::wstring& id,
    std::size_t& byteLength
) {
    if (!message.starts_with(RequestPrefix)) return false;
    const std::wstring_view suffix = message.substr(std::size(RequestPrefix) - 1);
    const std::size_t separator = suffix.find(L':');
    if (separator == std::wstring_view::npos) return false;
    const std::wstring_view idView = suffix.substr(0, separator);
    if (!IsValidTransferId(idView)) return false;
    const std::wstring_view lengthView = suffix.substr(separator + 1);
    if (lengthView.empty()) return false;
    std::uint64_t parsedLength = 0;
    for (wchar_t character : lengthView) {
        if (character < L'0' || character > L'9') return false;
        parsedLength = parsedLength * 10 + static_cast<std::uint64_t>(character - L'0');
        if (parsedLength > MaximumMessageBytes) return false;
    }
    id.assign(idView);
    byteLength = static_cast<std::size_t>(parsedLength);
    return true;
}
}
