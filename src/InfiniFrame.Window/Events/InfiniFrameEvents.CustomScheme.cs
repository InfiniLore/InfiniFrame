// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using InfiniFrame.NativeBridge.Delegates;
using InfiniFrame.NativeBridge.Parameters.Window;
using InfiniFrame.Utilities;
using Microsoft.Extensions.Logging;

namespace InfiniFrame.Window.Events;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public partial class InfiniFrameEvents {
    private const int StreamCopyBufferSize = 81920;
    private static readonly CppReleaseCustomSchemeResponseCallback ReleaseCustomSchemeResponse = ReleaseResponseStorage;
    private static readonly CppReleaseCustomSchemeResponseCallback ReleaseStreamingCustomSchemeResponse =
        ReleaseStreamingResponseStorage;
    private static readonly CppReadCustomSchemeResponseCallback ReadStreamingCustomSchemeResponse =
        ReadStreamingResponseBody;
    private static long _activeCustomSchemeResponseAllocations;
    private readonly CustomSchemeCookieJar _customSchemeCookieJar = new();

    /// <inheritdoc cref="IInfiniFrameEvents.OnCustomScheme" />
    public int OnCustomScheme(string url, ref CustomSchemeResponseDescriptor response)
        => ProcessCustomSchemeRequest(
            url,
            "GET",
            new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase),
            null,
            ref response
        );

    private int OnCustomSchemeNative(
        ref CustomSchemeRequestDescriptor request,
        ref CustomSchemeResponseDescriptor response
    ) {
        response = default;
        try {
            bool invalidHeaderMetadata = request.HeaderCount > CustomSchemeTransportLimits.MaximumHeaderCount
                || (request.HeaderCount > 0 && request.Headers == IntPtr.Zero);
            bool invalidStreamingBody = request.ReadBody != IntPtr.Zero
                && (request.BodyContext == IntPtr.Zero || request.Body != IntPtr.Zero);
            bool invalidBufferedBody = request.ReadBody == IntPtr.Zero
                && (request.BodyContext != IntPtr.Zero
                    || request.BodyLength == CustomSchemeRequestDescriptor.UnknownBodyLength
                    || (request.BodyLength > 0 && request.Body == IntPtr.Zero));
            bool invalidDescriptor = request.StructSize < (uint)Marshal.SizeOf<CustomSchemeRequestDescriptor>()
                || request.AbiVersion != CustomSchemeRequestDescriptor.CurrentAbiVersion
                || request.UriUtf8 == IntPtr.Zero
                || request.MethodUtf8 == IntPtr.Zero;
            if (invalidDescriptor || invalidHeaderMetadata
                || invalidStreamingBody
                || invalidBufferedBody)
                throw new InvalidDataException("Native custom-scheme request metadata is invalid or exceeds its limits.");

            string url = Marshal.PtrToStringUTF8(request.UriUtf8)
                ?? throw new InvalidDataException("Native custom-scheme request URI is not valid UTF-8.");
            string method = Marshal.PtrToStringUTF8(request.MethodUtf8)
                ?? throw new InvalidDataException("Native custom-scheme request method is not valid UTF-8.");
            int colonPos = url.IndexOf(':');
            if (colonPos <= 0)
                throw new InvalidDataException("The native custom-scheme request URI is malformed.");
            var headers = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            int headerSize = 0;
            int headerStride = Marshal.SizeOf<CustomSchemeHeaderDescriptor>();
            for (int index = 0; index < request.HeaderCount; index++) {
                IntPtr headerPointer = IntPtr.Add(request.Headers, checked(index * headerStride));
                var header = Marshal.PtrToStructure<CustomSchemeHeaderDescriptor>(headerPointer);
                string name = Marshal.PtrToStringUTF8(header.NameUtf8)
                    ?? throw new InvalidDataException("Native custom-scheme request header name is invalid.");
                string value = Marshal.PtrToStringUTF8(header.ValueUtf8)
                    ?? throw new InvalidDataException("Native custom-scheme request header value is invalid.");
                headerSize = checked(headerSize + Encoding.UTF8.GetByteCount(name) + Encoding.UTF8.GetByteCount(value));
                if (headerSize > CustomSchemeTransportLimits.MaximumHeaderBytes)
                    throw new InvalidDataException("Custom-scheme request headers exceed the configured size limit.");
                if (!headers.TryGetValue(name, out List<string>? values))
                    headers.Add(name, values = []);
                values.Add(value);
            }

            string scheme = url[..colonPos].ToLowerInvariant();
            CustomSchemeOptions options = GetCustomSchemeOptions(scheme);
            if (options.MaximumRequestBodyBytes is { } maximumBytes
                && request.BodyLength != CustomSchemeRequestDescriptor.UnknownBodyLength
                && request.BodyLength > (ulong)maximumBytes)
                throw new InvalidDataException($"Custom scheme request body exceeds the {maximumBytes}-byte limit.");

            CppReadCustomSchemeRequestCallback? readBody = request.ReadBody == IntPtr.Zero
                ? null
                : Marshal.GetDelegateForFunctionPointer<CppReadCustomSchemeRequestCallback>(request.ReadBody);
            Stream? body = request.BodyLength == 0 && request.ReadBody == IntPtr.Zero
                ? null
                : new NativeCustomSchemeRequestBodyStream(
                    request.Body,
                    request.BodyLength,
                    request.BodyContext,
                    readBody,
                    options.MaximumRequestBodyBytes
                );
            using (body)
                return ProcessCustomSchemeRequest(url, method, headers, body, ref response);
        }
        catch (Exception ex) when (ExceptionsUtility.IsNonFatalException(ex)) {
            // Exceptions must never unwind through a reverse P/Invoke boundary.
            ReleaseResponseDescriptor(response);
            response = default;
            Logger.LogError(ex, "Custom scheme request could not be processed");
            return 0;
        }
    }

    private int ProcessCustomSchemeRequest(
        string url,
        string method,
        Dictionary<string, List<string>> headers,
        Stream? body,
        ref CustomSchemeResponseDescriptor response
    ) {
        try {
            ArgumentNullException.ThrowIfNull(Sender);
            ArgumentNullException.ThrowIfNull(url);

            int colonPos = url.IndexOf(':');
            if (colonPos <= 0) {
                Logger.LogWarning("Ignoring malformed custom scheme URL: {Url}", url);
                return 0;
            }

            string scheme = url[..colonPos].ToLowerInvariant();
            if (!Uri.TryCreate(url, UriKind.Absolute, out _)) {
                Logger.LogWarning("Ignoring invalid custom scheme URL: {Url}", url);
                return 0;
            }

            string? origin = headers.TryGetValue("Origin", out List<string>? originValues)
                ? originValues.FirstOrDefault()
                : null;
            CustomSchemeOptions options = GetCustomSchemeOptions(scheme);
            Dictionary<string, string[]> requestHeaders = headers.ToDictionary(
                static pair => pair.Key,
                static pair => pair.Value.ToArray(),
                StringComparer.OrdinalIgnoreCase
            );
            if (options.EnableManagedCookieJar)
                _customSchemeCookieJar.AddRequestCookies(
                    scheme,
                    url,
                    method,
                    options.TreatAsSecure,
                    requestHeaders
                );
            var managedRequest = new CustomSchemeRequest(scheme, url, method, requestHeaders, body);
            CustomSchemeResponse? managedResponse;
            if (EventsStore.CustomSchemeRequestHandlers.TryInvoke(
                    scheme,
                    Sender,
                    managedRequest,
                    out CustomSchemeResponse? requestAwareResponse
                )) {
                managedResponse = requestAwareResponse;
            }
            else if (EventsStore.CustomScheme.TryInvoke(
                         scheme,
                         Sender,
                         url,
                         out (Stream? Data, string? ContentType) legacyResponse
                     )) {
                if (legacyResponse.Data is null) {
                    Logger.LogDebug("Custom scheme handler returned null content for URL '{Url}'", url);
                    return 0;
                }

                var legacyHeaders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
                    ["Content-Type"] = [
                        string.IsNullOrWhiteSpace(legacyResponse.ContentType)
                            ? "application/octet-stream"
                            : legacyResponse.ContentType
                    ]
                };
                managedResponse = new CustomSchemeResponse {
                    Headers = legacyHeaders,
                    Body = legacyResponse.Data
                };
            }
            else {
                Logger.LogDebug("Custom scheme could not be found for `{Scheme}`", scheme);
                return 0;
            }

            if (managedResponse is null)
                throw new InvalidDataException("Custom scheme handler returned a null response.");

            CustomSchemeResponse corsResponse = ApplyCorsOptions(managedResponse, options, url, origin);
            if (options.EnableStreamingResponses) {
                response = StreamResponse(corsResponse);
            }
            else {
                using (corsResponse.Body)
                    response = BufferResponse(corsResponse);
            }

            if (options.EnableManagedCookieJar)
                _customSchemeCookieJar.StoreResponseCookies(
                    scheme,
                    url,
                    options.TreatAsSecure,
                    managedResponse.Headers
                );

            return 1;
        }
        catch (Exception ex) when (ExceptionsUtility.IsNonFatalException(ex)) {
            ReleaseResponseDescriptor(response);
            response = default;
            Logger.LogError(ex, "Custom scheme handler failed for URL '{Url}'", url);
            return 0;
        }
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Methods
    // -----------------------------------------------------------------------------------------------------------------
    private void ApplyCustomSchemeNames(ref InfiniFrameNativeWindowParameters startupParameters) {
        string[] schemeNames = EventsStore.CustomScheme.Snapshot.Keys
            .Concat(EventsStore.CustomSchemeRequestHandlers.Snapshot.Keys)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        IntPtr[] customSchemeNameArray = CustomSchemeNameMemory.Allocate(schemeNames);

        CustomSchemeNameMemory.FreeAll(startupParameters.CustomSchemeNames);
        startupParameters.CustomSchemeNames = customSchemeNameArray;
        startupParameters.CustomSchemeRegistrationOptionsJson = SerializeCustomSchemeOptions(schemeNames);
    }

    private string SerializeCustomSchemeOptions(IEnumerable<string> schemeNames) {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) {
            writer.WriteStartObject();
            foreach (string scheme in schemeNames) {
                CustomSchemeOptions options = EventsStore.CustomSchemeRegistrationOptions.Snapshot
                    .TryGetValue(scheme, out CustomSchemeOptions? configuredOptions)
                        ? configuredOptions
                        : string.Equals(scheme, "app", StringComparison.OrdinalIgnoreCase)
                            ? CustomSchemeOptions.ApplicationDefaults
                            : new CustomSchemeOptions();
                writer.WritePropertyName(scheme);
                writer.WriteStartObject();
                writer.WriteBoolean(nameof(CustomSchemeOptions.HasAuthorityComponent), options.HasAuthorityComponent);
                writer.WriteBoolean(nameof(CustomSchemeOptions.TreatAsSecure), options.TreatAsSecure);
                writer.WriteBoolean(nameof(CustomSchemeOptions.EnableCors), options.EnableCors);
                writer.WritePropertyName(nameof(CustomSchemeOptions.AllowedOrigins));
                writer.WriteStartArray();
                foreach (string origin in options.AllowedOrigins)
                    writer.WriteStringValue(origin);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static CustomSchemeResponse ApplyCorsOptions(
        CustomSchemeResponse response,
        CustomSchemeOptions options,
        string requestUri,
        string? requestOrigin
    ) {
        var headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach ((string name, string[] values) in response.Headers) {
            if (IsCorsHeader(name)) continue;
            headers[name] = values;
        }

        if (!options.EnableCors
            || string.IsNullOrWhiteSpace(requestOrigin)
            || !IsAllowedOrigin(options, requestUri, requestOrigin)) return response with { Headers = headers };

        headers["Access-Control-Allow-Origin"] = [requestOrigin];
        headers["Access-Control-Allow-Credentials"] = ["true"];
        string[] vary = headers.TryGetValue("Vary", out string[]? existingVary)
            ? existingVary
            : [];
        headers["Vary"] = [.. vary.Where(value => !value.Split(',').Any(static token =>
            string.Equals(token.Trim(), "Origin", StringComparison.OrdinalIgnoreCase))), "Origin"];

        return response with { Headers = headers };
    }

    private static bool IsCorsHeader(string name)
        => string.Equals(name, "Access-Control-Allow-Origin", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "Access-Control-Allow-Credentials", StringComparison.OrdinalIgnoreCase);

    private static bool IsAllowedOrigin(CustomSchemeOptions options, string requestUri, string requestOrigin) {
        if (!Uri.TryCreate(requestOrigin, UriKind.Absolute, out Uri? origin))
            return false;
        if (options.AllowedOrigins.Count == 0) {
            return Uri.TryCreate(requestUri, UriKind.Absolute, out Uri? resource) && SameOrigin(origin, resource);
        }

        return options.AllowedOrigins.Any(allowed =>
            Uri.TryCreate(allowed, UriKind.Absolute, out Uri? allowedOrigin)
            && SameOrigin(origin, allowedOrigin));
    }

    private static bool SameOrigin(Uri left, Uri right)
        => string.Equals(left.Scheme, right.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(left.Host, right.Host, StringComparison.OrdinalIgnoreCase)
            && left.Port == right.Port;

    private CustomSchemeOptions GetCustomSchemeOptions(string scheme)
        => EventsStore.CustomSchemeRegistrationOptions.Snapshot
            .TryGetValue(scheme, out CustomSchemeOptions? configuredOptions)
                ? configuredOptions
                : scheme == "app" ? CustomSchemeOptions.ApplicationDefaults : new CustomSchemeOptions();

    private static CustomSchemeResponseDescriptor BufferResponse(CustomSchemeResponse response) {
        if (response.StatusCode is < 100 or > 599)
            throw new InvalidDataException("Custom scheme response status code must be between 100 and 599.");

        Dictionary<string, string[]> headers = ValidateResponseHeaders(response.Headers);
        string contentType = headers.TryGetValue("Content-Type", out string[]? contentTypes)
            && contentTypes.Length > 0
            ? string.Join(", ", contentTypes)
            : "application/octet-stream";
        byte[] contentTypeBytes = Encoding.UTF8.GetBytes(contentType);
        if (contentTypeBytes.Length > CustomSchemeResponseDescriptor.MaxContentTypeBytes)
            throw new InvalidDataException(
                $"Custom scheme content type exceeds the {CustomSchemeResponseDescriptor.MaxContentTypeBytes}-byte limit.");

        string reasonPhrase = string.IsNullOrWhiteSpace(response.ReasonPhrase)
            ? response.StatusCode == 200 ? "OK" : "Custom Scheme Response"
            : response.ReasonPhrase;
        ValidateHeaderValue(reasonPhrase, "reason phrase");
        byte[] reasonPhraseBytes = Encoding.UTF8.GetBytes(reasonPhrase);
        if (reasonPhraseBytes.Length > CustomSchemeResponseDescriptor.MaxReasonPhraseBytes)
            throw new InvalidDataException("Custom scheme response reason phrase is too long.");

        string additionalHeaders = string.Join(
            "\r\n",
            headers
                .Where(static pair => !string.Equals(pair.Key, "Content-Type", StringComparison.OrdinalIgnoreCase))
                .SelectMany(static pair => pair.Value.Select(value => $"{pair.Key}: {value}"))
        );
        byte[] additionalHeadersBytes = Encoding.UTF8.GetBytes(additionalHeaders);
        if (additionalHeadersBytes.Length > CustomSchemeResponseDescriptor.MaxResponseHeadersBytes)
            throw new InvalidDataException("Custom scheme response headers exceed the configured size limit.");

        Stream source = response.Body ?? Stream.Null;
        long? knownLength = TryGetRemainingLength(source);
        if (knownLength is < 0 || (ulong)(knownLength ?? 0) > CustomSchemeResponseDescriptor.MaxBufferedBodyBytes)
            throw new InvalidDataException(
                $"Custom scheme response exceeds the {CustomSchemeResponseDescriptor.MaxBufferedBodyBytes}-byte limit.");

        var metadata = new CustomSchemeResponseMetadata(
            contentTypeBytes,
            reasonPhraseBytes,
            additionalHeadersBytes,
            checked((uint)response.StatusCode)
        );
        return knownLength.HasValue
            ? BufferKnownLengthResponse(source, checked((int)knownLength.Value), metadata)
            : BufferUnknownLengthResponse(source, metadata);
    }

    private static CustomSchemeResponseDescriptor StreamResponse(CustomSchemeResponse response) {
        if (response.StatusCode is < 100 or > 599)
            throw new InvalidDataException("Custom scheme response status code must be between 100 and 599.");

        Dictionary<string, string[]> headers = ValidateResponseHeaders(response.Headers);
        string contentType = headers.TryGetValue("Content-Type", out string[]? contentTypes)
            && contentTypes.Length > 0
            ? string.Join(", ", contentTypes)
            : "application/octet-stream";
        byte[] contentTypeBytes = Encoding.UTF8.GetBytes(contentType);
        if (contentTypeBytes.Length > CustomSchemeResponseDescriptor.MaxContentTypeBytes)
            throw new InvalidDataException(
                $"Custom scheme content type exceeds the {CustomSchemeResponseDescriptor.MaxContentTypeBytes}-byte limit.");

        string reasonPhrase = string.IsNullOrWhiteSpace(response.ReasonPhrase)
            ? response.StatusCode == 200 ? "OK" : "Custom Scheme Response"
            : response.ReasonPhrase;
        ValidateHeaderValue(reasonPhrase, "reason phrase");
        byte[] reasonPhraseBytes = Encoding.UTF8.GetBytes(reasonPhrase);
        if (reasonPhraseBytes.Length > CustomSchemeResponseDescriptor.MaxReasonPhraseBytes)
            throw new InvalidDataException("Custom scheme response reason phrase is too long.");

        string additionalHeaders = string.Join(
            "\r\n",
            headers
                .Where(static pair => !string.Equals(pair.Key, "Content-Type", StringComparison.OrdinalIgnoreCase))
                .SelectMany(static pair => pair.Value.Select(value => $"{pair.Key}: {value}"))
        );
        byte[] additionalHeadersBytes = Encoding.UTF8.GetBytes(additionalHeaders);
        if (additionalHeadersBytes.Length > CustomSchemeResponseDescriptor.MaxResponseHeadersBytes)
            throw new InvalidDataException("Custom scheme response headers exceed the configured size limit.");

        Stream source = response.Body ?? Stream.Null;
        long? knownLength = TryGetRemainingLength(source);
        if (knownLength is < 0)
            throw new InvalidDataException("Custom scheme response body length is invalid.");
        var metadata = new CustomSchemeResponseMetadata(
            contentTypeBytes,
            reasonPhraseBytes,
            additionalHeadersBytes,
            checked((uint)response.StatusCode)
        );
        IntPtr metadataStorage = AllocateResponseStorage(bodyLength: 0, metadata);
        GCHandle ownerHandle = default;
        try {
            WriteResponseMetadata(metadataStorage, bodyLength: 0, metadata);
            var owner = new StreamingCustomSchemeResponseStorage(source, metadataStorage);
            ownerHandle = GCHandle.Alloc(owner);
            IntPtr contentTypePointer = metadataStorage;
            IntPtr reasonPhrasePointer = IntPtr.Add(contentTypePointer, metadata.ContentType.Length + 1);
            IntPtr responseHeaders = IntPtr.Add(
                reasonPhrasePointer,
                metadata.ReasonPhrase.Length + 1
            );

            return new CustomSchemeResponseDescriptor {
                StructSize = checked((uint)Marshal.SizeOf<CustomSchemeResponseDescriptor>()),
                AbiVersion = CustomSchemeResponseDescriptor.CurrentAbiVersion,
                StatusCode = metadata.StatusCode,
                BodyKind = CustomSchemeResponseDescriptor.StreamBodyKind,
                ContentLength = knownLength is { } length
                    ? checked((ulong)length)
                    : CustomSchemeResponseDescriptor.UnknownContentLength,
                Body = IntPtr.Zero,
                ContentTypeUtf8 = contentTypePointer,
                ReasonPhraseUtf8 = reasonPhrasePointer,
                HeadersUtf8 = responseHeaders,
                OwnerContext = GCHandle.ToIntPtr(ownerHandle),
                Release = Marshal.GetFunctionPointerForDelegate(ReleaseStreamingCustomSchemeResponse),
                ReadBody = Marshal.GetFunctionPointerForDelegate(ReadStreamingCustomSchemeResponse)
            };
        }
        catch {
            if (ownerHandle.IsAllocated) {
                ReleaseStreamingResponseStorage(GCHandle.ToIntPtr(ownerHandle));
            }
            else {
                try {
                    source.Dispose();
                }
                finally {
                    ReleaseResponseStorage(metadataStorage);
                }
            }

            throw;
        }
    }

    private static Dictionary<string, string[]> ValidateResponseHeaders(
        IReadOnlyDictionary<string, string[]> headers
    ) {
        ArgumentNullException.ThrowIfNull(headers);
        if (headers.Count > CustomSchemeTransportLimits.MaximumHeaderCount)
            throw new InvalidDataException("Custom scheme response contains too many headers.");

        var validated = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        int totalBytes = 0;
        int totalHeaderCount = 0;
        foreach ((string name, string[] values) in headers) {
            ValidateHeaderName(name);
            ArgumentNullException.ThrowIfNull(values);
            totalHeaderCount = checked(totalHeaderCount + values.Length);
            if (totalHeaderCount > CustomSchemeTransportLimits.MaximumHeaderCount)
                throw new InvalidDataException("Custom scheme response contains too many header values.");
            string[] valueCopy = new string[values.Length];
            for (int index = 0; index < values.Length; index++) {
                string value = values[index] ?? throw new InvalidDataException("Custom scheme response header value cannot be null.");
                ValidateHeaderValue(value, $"header '{name}'");
                totalBytes = checked(totalBytes + Encoding.UTF8.GetByteCount(name) + Encoding.UTF8.GetByteCount(value));
                if (totalBytes > CustomSchemeTransportLimits.MaximumHeaderBytes)
                    throw new InvalidDataException("Custom scheme response headers exceed the configured size limit.");
                valueCopy[index] = value;
            }

            validated[name] = valueCopy;
        }

        return validated;
    }

    private static void ValidateHeaderName(string name) {
        if (string.IsNullOrWhiteSpace(name)
            || name.Any(character => !char.IsAsciiLetterOrDigit(character)
                && character is not '!' and not '#' and not '$' and not '%' and not '&'
                and not '\'' and not '*' and not '+' and not '-' and not '.' and not '^'
                and not '_' and not '`' and not '|' and not '~'))
            throw new InvalidDataException("Custom scheme response header name is invalid.");
    }

    private static void ValidateHeaderValue(string value, string description) {
        if (value.Any(static character => character < 0x20 && character != '\t' || character == 0x7f))
            throw new InvalidDataException($"Custom scheme response {description} contains invalid control characters.");
    }

    private static long? TryGetRemainingLength(Stream source) {
        if (!source.CanSeek) return null;

        try {
            return checked(source.Length - source.Position);
        }
        catch (NotSupportedException) {
            return null;
        }
    }

    private static CustomSchemeResponseDescriptor BufferKnownLengthResponse(
        Stream source,
        int reservedBodyLength,
        CustomSchemeResponseMetadata metadata
    ) {
        IntPtr storage = AllocateResponseStorage(reservedBodyLength, metadata);
        byte[] copyBuffer = ArrayPool<byte>.Shared.Rent(Math.Min(StreamCopyBufferSize, Math.Max(reservedBodyLength, 1)));
        int written = 0;
        try {
            while (written < reservedBodyLength) {
                int read = source.Read(copyBuffer, 0, Math.Min(copyBuffer.Length, reservedBodyLength - written));
                if (read == 0) break;

                Marshal.Copy(copyBuffer, 0, IntPtr.Add(storage, written), read);
                written = checked(written + read);
            }

            if (written == reservedBodyLength && source.ReadByte() != -1)
                throw new InvalidDataException("Custom scheme stream grew while it was being read.");

            WriteResponseMetadata(storage, written, metadata);
            return CreateOwnedResponse(storage, written, metadata);
        }
        catch {
            ReleaseResponseStorage(storage);
            throw;
        }
        finally {
            ArrayPool<byte>.Shared.Return(copyBuffer);
        }
    }

    private static CustomSchemeResponseDescriptor BufferUnknownLengthResponse(
        Stream source,
        CustomSchemeResponseMetadata metadata
    ) {
        using var buffered = new MemoryStream();
        byte[] copyBuffer = ArrayPool<byte>.Shared.Rent(StreamCopyBufferSize);
        try {
            while (true) {
                int read = source.Read(copyBuffer, 0, copyBuffer.Length);
                if (read == 0) break;

                if ((ulong)buffered.Length + (uint)read > CustomSchemeResponseDescriptor.MaxBufferedBodyBytes)
                    throw new InvalidDataException(
                        $"Custom scheme response exceeds the {CustomSchemeResponseDescriptor.MaxBufferedBodyBytes}-byte limit.");

                buffered.Write(copyBuffer, 0, read);
            }
        }
        finally {
            ArrayPool<byte>.Shared.Return(copyBuffer);
        }

        int bodyLength = checked((int)buffered.Length);
        IntPtr storage = AllocateResponseStorage(bodyLength, metadata);
        try {
            if (bodyLength > 0) {
                ArraySegment<byte> body = buffered.TryGetBuffer(out ArraySegment<byte> segment)
                    ? segment
                    : throw new InvalidOperationException("Could not access the buffered custom scheme response.");
                Marshal.Copy(body.Array!, body.Offset, storage, bodyLength);
            }

            WriteResponseMetadata(storage, bodyLength, metadata);
            return CreateOwnedResponse(storage, bodyLength, metadata);
        }
        catch {
            ReleaseResponseStorage(storage);
            throw;
        }
    }

    private static IntPtr AllocateResponseStorage(int bodyLength, CustomSchemeResponseMetadata metadata) {
        int allocationSize = checked(
            bodyLength
            + metadata.ContentType.Length + 1
            + metadata.ReasonPhrase.Length + 1
            + metadata.Headers.Length + 1
        );
        IntPtr storage = Marshal.AllocCoTaskMem(allocationSize);
        if (storage == IntPtr.Zero)
            throw new InsufficientMemoryException($"Failed to allocate {allocationSize} bytes for custom scheme response.");

        Interlocked.Increment(ref _activeCustomSchemeResponseAllocations);
        return storage;
    }

    private static void WriteResponseMetadata(
        IntPtr storage,
        int bodyLength,
        CustomSchemeResponseMetadata metadata
    ) {
        IntPtr contentType = IntPtr.Add(storage, bodyLength);
        WriteNullTerminated(contentType, metadata.ContentType);
        IntPtr reasonPhrase = IntPtr.Add(contentType, metadata.ContentType.Length + 1);
        WriteNullTerminated(reasonPhrase, metadata.ReasonPhrase);
        IntPtr headers = IntPtr.Add(reasonPhrase, metadata.ReasonPhrase.Length + 1);
        WriteNullTerminated(headers, metadata.Headers);
    }

    private static void WriteNullTerminated(IntPtr destination, byte[] value) {
        if (value.Length > 0) Marshal.Copy(value, 0, destination, value.Length);
        Marshal.WriteByte(destination, value.Length, 0);
    }

    private static CustomSchemeResponseDescriptor CreateOwnedResponse(
        IntPtr storage,
        int bodyLength,
        CustomSchemeResponseMetadata metadata
    ) {
        IntPtr contentType = IntPtr.Add(storage, bodyLength);
        IntPtr reasonPhrase = IntPtr.Add(contentType, metadata.ContentType.Length + 1);
        IntPtr headers = IntPtr.Add(reasonPhrase, metadata.ReasonPhrase.Length + 1);
        return new CustomSchemeResponseDescriptor {
        StructSize = checked((uint)Marshal.SizeOf<CustomSchemeResponseDescriptor>()),
        AbiVersion = CustomSchemeResponseDescriptor.CurrentAbiVersion,
        StatusCode = metadata.StatusCode,
        BodyKind = CustomSchemeResponseDescriptor.BufferedBodyKind,
        ContentLength = checked((ulong)bodyLength),
        Body = bodyLength == 0 ? IntPtr.Zero : storage,
        ContentTypeUtf8 = contentType,
        ReasonPhraseUtf8 = reasonPhrase,
        HeadersUtf8 = headers,
        OwnerContext = storage,
        Release = Marshal.GetFunctionPointerForDelegate(ReleaseCustomSchemeResponse)
        };
    }

    private static int ReadStreamingResponseBody(
        IntPtr ownerContext,
        IntPtr destination,
        ulong capacity,
        out ulong bytesRead
    ) {
        bytesRead = 0;
        if (ownerContext == IntPtr.Zero || capacity > 0 && destination == IntPtr.Zero || capacity > int.MaxValue)
            return 0;

        byte[] copyBuffer = ArrayPool<byte>.Shared.Rent(StreamCopyBufferSize);
        try {
            GCHandle handle = GCHandle.FromIntPtr(ownerContext);
            if (handle.Target is not StreamingCustomSchemeResponseStorage owner)
                return 0;

            int requested = checked((int)capacity);
            int totalRead = 0;
            while (totalRead < requested) {
                int read = owner.Body.Read(
                    copyBuffer,
                    0,
                    Math.Min(copyBuffer.Length, requested - totalRead)
                );
                if (read == 0)
                    break;

                Marshal.Copy(
                    copyBuffer,
                    0,
                    IntPtr.Add(destination, totalRead),
                    read
                );
                totalRead = checked(totalRead + read);
            }

            bytesRead = checked((ulong)totalRead);
            return 1;
        }
        catch (Exception exception) when (ExceptionsUtility.IsNonFatalException(exception)) {
            return 0;
        }
        finally {
            ArrayPool<byte>.Shared.Return(copyBuffer);
        }
    }

    private static void ReleaseStreamingResponseStorage(IntPtr ownerContext) {
        if (ownerContext == IntPtr.Zero)
            return;

        GCHandle handle = GCHandle.FromIntPtr(ownerContext);
        try {
            if (handle.Target is StreamingCustomSchemeResponseStorage owner) {
                try {
                    owner.Body.Dispose();
                }
                catch (Exception exception) when (ExceptionsUtility.IsNonFatalException(exception)) {
                    // A cleanup error must not cross the reverse P/Invoke boundary.
                }

                ReleaseResponseStorage(owner.MetadataStorage);
            }
        }
        finally {
            if (handle.IsAllocated)
                handle.Free();
        }
    }

    private static void ReleaseResponseDescriptor(CustomSchemeResponseDescriptor response) {
        if (response.OwnerContext == IntPtr.Zero || response.Release == IntPtr.Zero)
            return;

        try {
            Marshal.GetDelegateForFunctionPointer<CppReleaseCustomSchemeResponseCallback>(response.Release)(
                response.OwnerContext
            );
        }
        catch (Exception exception) when (ExceptionsUtility.IsNonFatalException(exception)) {
            // Cleanup errors must not cross the reverse P/Invoke boundary.
        }
    }

    private static void ReleaseResponseStorage(IntPtr ownerContext) {
        if (ownerContext == IntPtr.Zero) return;

        Marshal.FreeCoTaskMem(ownerContext);
        Interlocked.Decrement(ref _activeCustomSchemeResponseAllocations);
    }

}
