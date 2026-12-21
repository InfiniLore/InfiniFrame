/**
 * @file Native interop bridge. Installs the window.infiniframe.host object that communicates with the native WebView host.
 */
// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
import type {
	InfiniFrameHostBridge,
	InfiniFrameSetup,
	InteropEnvelopeCommand,
	InteropEnvelopeV1,
} from "../../Contracts";
import {
	getInteropMessageMaxSizeBytes,
	InteropEnvelopeVersion,
	InteropGetCommand,
	InteropPostCommand,
	parseIncomingMessage,
} from "../EnvelopeProtocol/InteropEnvelopeProtocol";
import {
	createMessageChunks,
	MessageChunkReassembler,
} from "../EnvelopeProtocol/MessageChunkTransport";
import {
	createRawMessageChunks,
	RawMessageChunkReassembler,
} from "../EnvelopeProtocol/RawMessageChunkTransport";

// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
const GetMessageResponseId = "__infiniframe:get:response";
const GetMessageTimeoutMs = 10_000;

interface NativeByteWebView {
	postMessage?(message: string): void;
	addEventListener(type: string, listener: (event: unknown) => void): void;
	releaseBuffer?(buffer: ArrayBuffer): void;
}

interface PendingNativeBytePost {
	bytes: Uint8Array;
	resolve: () => void;
	reject: (error: Error) => void;
	timeout: number;
}
interface NativeWebViewMessageEvent {
	data: unknown;
	additionalObjects?: ArrayLike<unknown>;
}

const NativeByteRequestPrefix = "__infiniframe:native-bytes:request:v1:";
const NativeByteCompletePrefix = "__infiniframe:native-bytes:complete:v1:";
const NativeByteFailedPrefix = "__infiniframe:native-bytes:failed:v1:";
const NativeByteReleasePrefix = "__infiniframe:native-bytes:release:v1:";
const NativeByteAckPrefix = "__infiniframe:native-bytes:ack:v1:";
const NativeByteTransferLifetimeMs = 30_000;

const receiveCallbacks = new Set<(message: string) => void>();
const receiveBytesCallbacks = new Set<(message: Uint8Array) => void>();
const pendingNativeBytePosts = new Map<string, PendingNativeBytePost>();
let pendingNativeByteBytes = 0;
const internalReceiveCallbacks = new Set<(message: string) => boolean>();
let receiveBridgeAttached = false;
let byteReceiveBridgeAttached = false;
let internalReceiveBridgeAttached = false;
const internalReceiveBridgeAnchor = (_message: string) => {};
const messageChunkReassembler = new MessageChunkReassembler();
const rawMessageChunkReassembler = new RawMessageChunkReassembler();

/**
 * Resets the internal bridge state, clearing all registered receive callbacks and the bridge-attached flag.
 *
 * @returns {void}
 */
export function resetNativeInteropBridgeState(): void {
	receiveCallbacks.clear();
	receiveBytesCallbacks.clear();
	for (const pending of pendingNativeBytePosts.values()) {
		window.clearTimeout(pending.timeout);
		pending.reject(new Error("Native byte-message bridge reset."));
	}
	pendingNativeBytePosts.clear();
	pendingNativeByteBytes = 0;
	internalReceiveCallbacks.clear();
	receiveBridgeAttached = false;
	byteReceiveBridgeAttached = false;
	internalReceiveBridgeAttached = false;
	rawMessageChunkReassembler.clear();
}

/** Registers an internal protocol consumer that may prevent a host message from reaching public raw callbacks. */
export function registerInternalWebMessageHandler(
	callback: (message: string) => boolean,
): () => void {
	internalReceiveCallbacks.add(callback);
	if (!internalReceiveBridgeAttached && window.infiniframe?.host?.receiveCallback) {
		window.infiniframe.host.receiveCallback(internalReceiveBridgeAnchor);
		internalReceiveBridgeAttached = true;
	}
	return () => internalReceiveCallbacks.delete(callback);
}

/**
 * Installs the native interop bridge on `window.infiniframe.host`, wiring up {@link InfiniFrameHostBridge.postData},
 * {@link InfiniFrameHostBridge.postBytes}, {@link InfiniFrameHostBridge.receiveCallback},
 * {@link InfiniFrameHostBridge.receiveBytesCallback}, and {@link InfiniFrameHostBridge.getDataAsync}.
 *
 * @param setup - The setup guard that tracks which initializations have already been performed.
 * @returns {void}
 */
export function installNativeInteropBridge(setup: InfiniFrameSetup): void {
	if (setup.nativeInteropBridgeInitialized) return;
	setup.nativeInteropBridgeInitialized = true;

	window.infiniframe = window.infiniframe ?? ({} as Window["infiniframe"]);
	const host = (window.infiniframe.host ?? {}) as InfiniFrameHostBridge;
	const existingPostData = host.postData;
	const existingPostText = host.postText;
	const existingReceiveCallback = host.receiveCallback;
	const existingGetData = host.getDataAsync;

	host.postData = (envelope: InteropEnvelopeV1 | string) => {
		dispatchEnvelopeToHost(envelope, existingPostData);
	};
	host.postText = (message: string) => {
		dispatchRawTextToHost(message, existingPostText);
	};
	host.postBytes = (message: ArrayBuffer | ArrayBufferView) => {
		const bytes = copyBytePayload(message);
		const maximumBytes = getInteropMessageMaxSizeBytes();
		if (bytes.byteLength > maximumBytes)
			return Promise.reject(new RangeError(
				`Binary web message exceeds the configured ${maximumBytes}-byte per-window limit.`,
			));
		const webview = window.chrome?.webview as unknown as NativeByteWebView | undefined;
		if (webview?.postMessage) {
			attachByteReceiveBridge();
			if (pendingNativeBytePosts.size >= 4
				|| pendingNativeByteBytes + bytes.byteLength > Math.min(64 * 1024 * 1024, maximumBytes * 2))
				return Promise.reject(new Error("Native byte-message transfer capacity is exhausted."));
			return postWebView2BytePayload(webview, bytes);
		}

		const webkitHandler = window.webkit?.messageHandlers?.infiniFrameInterop as unknown as
			| { postMessage(message: unknown): void }
			| undefined;
		if (webkitHandler?.postMessage) {
			const platform = (window as Window & { __infiniframe_native_byte_platform?: string })
				.__infiniframe_native_byte_platform;
			const isWkWebView = platform === "wkwebview";
			if (isWkWebView && bytes.byteLength > 1024 * 1024)
				return Promise.reject(new RangeError("WKWebView's native property-list byte route is limited to 1 MiB."));
			// WebKitGTK may expose a posted typed array as an opaque JSC object instead of a
			// JSC typed-array value. Use the same explicit envelope as WKWebView so native
			// adapters can identify and validate the byte payload consistently.
			webkitHandler.postMessage({ __infiniframeBinaryV1: true, bytes: Array.from(bytes) });
			return Promise.resolve();
		}

		return Promise.reject(new Error("This WebView adapter does not expose a native byte-message route."));
	};
	host.receiveCallback = (callback: (message: string) => void) => {
		registerWebMessageReceiver(callback, existingReceiveCallback);
	};
	host.receiveBytesCallback = (callback: (message: Uint8Array) => void) => {
		receiveBytesCallbacks.add(callback);
		attachByteReceiveBridge();
		return () => receiveBytesCallbacks.delete(callback);
	};
	host.getDataAsync = (message: InteropEnvelopeV1 | string) => {
		return requestMessageFromHost(
			message,
			host,
			existingGetData,
			existingReceiveCallback,
		);
	};

	window.infiniframe.host = host;
}

function dispatchRawTextToHost(
	message: string,
	existingPostText?: (message: string) => void,
): void {
	if (typeof message !== "string") {
		console.warn("Ignoring non-string raw host bridge payload.");
		return;
	}

	const frames = createRawMessageChunks(message);
	if (existingPostText) {
		try {
			for (const frame of frames) existingPostText(frame);
			return;
		} catch (error) {
			console.warn(
				"Existing InfiniFrame raw-text bridge failed. Falling back to platform adapters.",
				error,
			);
		}
	}

	for (const frame of frames) postToPlatform(frame);
}

/**
 * Dispatches an envelope or raw string message to the native host via the existing bridge or platform adapter.
 *
 * @param envelope - The envelope object or raw string to send.
 * @param existingPostData - Optional previously-installed post-data handler to try first.
 * @returns {void}
 */
function dispatchEnvelopeToHost(
	envelope: InteropEnvelopeV1 | string,
	existingPostData?: (envelope: InteropEnvelopeV1 | string) => void,
): void {
	if (typeof envelope === "string") {
		if (envelope.trim().length === 0) {
			console.warn("Ignoring empty host bridge payload.");
			return;
		}

		const frames = createMessageChunks(envelope);
		if (existingPostData) {
			try {
				for (const frame of frames) existingPostData(frame);
				return;
			} catch (error) {
				console.warn(
					"Existing InfiniFrame host bridge failed. Falling back to platform adapters.",
					error,
				);
			}
		}

		for (const frame of frames) postToPlatform(frame);
		return;
	}

	const normalized = normalizeEnvelope(envelope);
	if (!normalized) {
		return;
	}

	const serializedEnvelope = JSON.stringify(normalized);
	const frames = createMessageChunks(serializedEnvelope);

	if (existingPostData) {
		try {
			// Prefer the string contract for host adapters that only accept raw messages.
			for (const frame of frames) existingPostData(frame);
			return;
		} catch (error) {
			if (frames.length === 1) {
				try {
					// Backward compatibility for adapters that still expect an envelope object.
					existingPostData(normalized);
					return;
				} catch {
					// Continue with the native platform bridge below.
				}
			}

			console.warn(
				"Existing InfiniFrame host bridge failed. Falling back to platform adapters.",
				error,
			);
		}
	}

	for (const frame of frames) postToPlatform(frame);
}

/**
 * Sends a get-style message to the host and returns a promise that resolves with the host response.
 *
 * @param message - The envelope object or string message to request from the host.
 * @param host - The host bridge instance used to post the request.
 * @param existingGetData - Optional previously-installed get-data handler to try first.
 * @param existingReceiveCallback - Optional previously-installed receive callback handler to try first.
 * @returns A promise that resolves with the host response string.
 */
function requestMessageFromHost(
	message: InteropEnvelopeV1 | string,
	host: InfiniFrameHostBridge,
	existingGetData?: (
		message: InteropEnvelopeV1 | string,
	) => Promise<string> | string,
	existingReceiveCallback?: (callback: (message: string) => void) => void,
): Promise<string> {
	const normalizedMessage = normalizeGetMessageInput(message);
	if (!normalizedMessage) {
		return Promise.reject(new Error("Host getDataAsync payload is invalid."));
	}

	if (existingGetData) {
		try {
			const existingResult = existingGetData(normalizedMessage);
			if (
				existingResult
				&& typeof (existingResult as Promise<string>).then === "function"
			) {
				return existingResult as Promise<string>;
			}

			return Promise.resolve(String(existingResult ?? ""));
		} catch (error) {
			console.warn(
				"Existing InfiniFrame getDataAsync bridge failed. Falling back to request/response transport.",
				error,
			);
		}
	}

	const requestId = createRequestId();

	return new Promise<string>((resolve, reject) => {
		const timeout = window.setTimeout(() => {
			unregisterWebMessageReceiver(responseCallback);
			reject(
				new Error("Timed out waiting for getDataAsync response from host."),
			);
		}, GetMessageTimeoutMs);

		const responseCallback = (rawMessage: string) => {
			const parsed = parseIncomingMessage(rawMessage);
			if (
				"error" in parsed
				|| parsed.messageId !== GetMessageResponseId
				|| !parsed.payload
			) {
				return;
			}

			let payload: unknown;
			try {
				payload = JSON.parse(parsed.payload);
			} catch {
				return;
			}

			if (
				!isGetMessageResponsePayload(payload)
				|| payload.requestId !== requestId
			) {
				return;
			}

			window.clearTimeout(timeout);
			unregisterWebMessageReceiver(responseCallback);

			if (payload.success) {
				resolve(payload.data ?? "");
				return;
			}

			reject(new Error(payload.error ?? "Host getDataAsync failed."));
		};

		registerWebMessageReceiver(responseCallback, existingReceiveCallback);
		const requestEnvelope = createGetRequestEnvelope(
			normalizedMessage,
			requestId,
		);

		if (!requestEnvelope) {
			window.clearTimeout(timeout);
			unregisterWebMessageReceiver(responseCallback);
			reject(new Error("Host getDataAsync payload is invalid."));
			return;
		}

		host.postData?.(requestEnvelope);
	});
}

/**
 * Creates a get-request envelope from a normalized message and request ID.
 *
 * @param normalizedMessage - The normalized envelope or string message.
 * @param requestId - The unique request identifier to include in the envelope.
 * @returns A normalized {@link InteropEnvelopeV1} for a get request, or null if the input is invalid.
 */
function createGetRequestEnvelope(
	normalizedMessage: InteropEnvelopeV1 | string,
	requestId: string,
): InteropEnvelopeV1 | null {
	if (typeof normalizedMessage !== "string") {
		return normalizeEnvelope(normalizedMessage, InteropGetCommand, requestId);
	}

	try {
		const parsed = JSON.parse(normalizedMessage) as unknown;
		if (isObject(parsed)) {
			return normalizeEnvelope(
				parsed as unknown as InteropEnvelopeV1,
				InteropGetCommand,
				requestId,
			);
		}
	} catch {
		// A plain string is treated as the message id for a get request.
	}

	return normalizeEnvelope(
		{ id: normalizedMessage, version: InteropEnvelopeVersion },
		InteropGetCommand,
		requestId,
	);
}

/**
 * Normalizes a get-message input by trimming strings and validating envelope objects.
 *
 * @param message - The raw message input (string or envelope object).
 * @returns The trimmed string or normalized envelope, or null if the input is invalid.
 */
function normalizeGetMessageInput(
	message: InteropEnvelopeV1 | string,
): InteropEnvelopeV1 | string | null {
	if (typeof message === "string") {
		const trimmed = message.trim();
		if (trimmed.length === 0) {
			return null;
		}

		return trimmed;
	}

	const normalizedEnvelope = normalizeEnvelope(message);
	if (!normalizedEnvelope) {
		return null;
	}

	return normalizedEnvelope;
}

/**
 * Generates a unique request ID using a timestamp and random hex bytes.
 *
 * @returns A unique request ID string prefixed with `if_req_`.
 */
function createRequestId(): string {
	const randomBytes = new Uint8Array(16);
	crypto.getRandomValues(randomBytes);
	const randomHex = Array.from(randomBytes, (b) =>
		b.toString(16).padStart(2, "0"),
	).join("");
	return `if_req_${Date.now().toString(36)}_${randomHex}`;
}

/**
 * Normalizes an envelope object by filling in missing fields and validating required properties.
 *
 * @param envelope - The raw envelope object to normalize.
 * @param command - Optional command to override the envelope's command field.
 * @param requestId - Optional request ID to override the envelope's requestId field.
 * @returns A fully normalized {@link InteropEnvelopeV1}, or null if the envelope is invalid.
 */
function normalizeEnvelope(
	envelope: InteropEnvelopeV1,
	command?: InteropEnvelopeCommand,
	requestId?: string,
): InteropEnvelopeV1 | null {
	if (!envelope || typeof envelope !== "object") {
		console.warn("Host bridge payload must be an envelope object.");
		return null;
	}

	// noinspection SuspiciousTypeOfGuard
	if (typeof envelope.id !== "string" || envelope.id.trim().length === 0) {
		console.warn("Host bridge envelope requires a non-empty 'id'.");
		return null;
	}

	const normalized: InteropEnvelopeV1 = {
		id: envelope.id,
		command: command ?? envelope.command ?? InteropPostCommand,
		requestId: requestId ?? envelope.requestId,
		data: envelope.data,
		version: InteropEnvelopeVersion,
	};

	// noinspection SuspiciousTypeOfGuard
	if (
		envelope.channel !== undefined
		&& typeof envelope.channel === "string"
		&& envelope.channel.trim().length > 0
	) {
		normalized.channel = envelope.channel;
	}

	return normalized;
}

/**
 * Registers a callback to receive messages from the native host.
 *
 * @param callback - The callback function to invoke when a message is received.
 * @param existingReceiveCallback - Optional previously-installed receive callback handler to try first.
 * @returns {void}
 */
function registerWebMessageReceiver(
	callback: (message: string) => void,
	existingReceiveCallback?: (callback: (message: string) => void) => void,
): void {
	receiveCallbacks.add(callback);
	attachReceiveBridgeOnce(existingReceiveCallback);
}

/**
 * Unregisters a previously registered message receive callback.
 *
 * @param callback - The callback function to remove from the receive set.
 * @returns {void}
 */
function unregisterWebMessageReceiver(
	callback: (message: string) => void,
): void {
	receiveCallbacks.delete(callback);
}

/**
 * Attaches the platform-specific receive bridge exactly once, dispatching messages to all registered callbacks.
 *
 * @param existingReceiveCallback - Optional previously-installed receive callback handler to try first.
 * @returns {void}
 */
function attachReceiveBridgeOnce(
	existingReceiveCallback?: (callback: (message: string) => void) => void,
): void {
	if (receiveBridgeAttached) {
		return;
	}

	const dispatch = (message: string) => {
		if (typeof message !== "string") return;
		if (
			message.startsWith(NativeByteAckPrefix)
			|| message.startsWith(NativeByteReleasePrefix)
			|| message.startsWith(NativeByteCompletePrefix)
			|| message.startsWith(NativeByteFailedPrefix)
			|| message.startsWith(NativeByteRequestPrefix)
		) return;

		const rawChunkResult = rawMessageChunkReassembler.accept(message);
		if (rawChunkResult.kind === "pending") return;
		if (rawChunkResult.kind === "rejected") {
			console.warn("Rejected native raw web-message chunk.", rawChunkResult.reason);
			return;
		}
		if (rawChunkResult.kind === "complete") {
			message = rawChunkResult.message;
		} else {
			const chunkResult = messageChunkReassembler.accept(message);
			if (chunkResult.kind === "pending") return;
			if (chunkResult.kind === "rejected") {
				console.warn("Rejected native web-message chunk.", chunkResult.reason);
				return;
			}

			if (chunkResult.kind === "complete") message = chunkResult.message;
		}

		for (const internalCallback of internalReceiveCallbacks) {
			try {
				if (internalCallback(message)) return;
			} catch (error) {
				console.warn("Internal native web-message handler failed.", error);
			}
		}

		for (const callback of receiveCallbacks) {
			callback(message);
		}
	};

	if (existingReceiveCallback) {
		try {
			existingReceiveCallback(dispatch);
			receiveBridgeAttached = true;
			return;
		} catch (error) {
			console.warn(
				"Existing InfiniFrame host receive bridge failed. Falling back to platform adapters.",
				error,
			);
		}
	}

	if (window.chrome?.webview?.addEventListener) {
		window.chrome.webview.addEventListener("message", (event) =>
			dispatch(event.data),
		);
		receiveBridgeAttached = true;
		return;
	}

	if (window.webkit?.messageHandlers?.infiniFrameInterop) {
		Object.defineProperty(window, "__infiniframe_dispatch", {
			value: dispatch,
			writable: false,
			configurable: false,
			enumerable: false,
		});
		receiveBridgeAttached = true;
		return;
	}

	console.warn(
		"Receive message registration failed. No supported host receive transport was found.",
	);
}

/**
 * Posts a raw string message to the native host using the platform-specific transport.
 *
 * @param message - The serialized message string to send.
 * @returns {void}
 */
function postToPlatform(message: string): void {
	try {
		if (window.chrome?.webview?.postMessage) {
			window.chrome.webview.postMessage(message);
			return;
		}

		if (window.webkit?.messageHandlers?.infiniFrameInterop?.postMessage) {
			window.webkit.messageHandlers.infiniFrameInterop.postMessage(message);
			return;
		}

		console.warn("[InfiniFrame] No native bridge available:", message);
	} catch (error) {
		console.error(
			"[InfiniFrame] Native WebView rejected a web-message frame.",
			{ utf8Bytes: getUtf8ByteCount(message), error },
		);
		throw error;
	}
}

function attachByteReceiveBridge(): void {
	const target = window as Window & {
		__infiniframe_dispatch_bytes?: (bytes: ArrayBuffer | ArrayBufferView) => void;
	};
	if (!target.__infiniframe_dispatch_bytes) {
		Object.defineProperty(target, "__infiniframe_dispatch_bytes", {
			value: (payload: ArrayBuffer | ArrayBufferView) => {
				const bytes = copyBytePayload(payload);
				for (const callback of receiveBytesCallbacks) callback(bytes);
			},
			writable: false,
			configurable: true,
			enumerable: false,
		});
	}

	if (byteReceiveBridgeAttached) return;
	byteReceiveBridgeAttached = true;
	const webview = window.chrome?.webview as unknown as NativeByteWebView | undefined;
	if (webview?.addEventListener)
		webview.addEventListener("message", (event) => {
			void handleNativeByteWebViewMessage(event as NativeWebViewMessageEvent, webview);
		});
}

function postWebView2BytePayload(
	webview: NativeByteWebView,
	bytes: Uint8Array,
): Promise<void> {
	const transferId = createNativeByteTransferId();
	return new Promise<void>((resolve, reject) => {
		const timeout = window.setTimeout(() => {
			finishNativeBytePost(transferId, new Error("Timed out waiting for native byte-message receipt."));
		}, NativeByteTransferLifetimeMs);
		pendingNativeBytePosts.set(transferId, { bytes, resolve, reject, timeout });
		pendingNativeByteBytes += bytes.byteLength;
		try {
			webview.postMessage?.(`${NativeByteRequestPrefix}${transferId}:${bytes.byteLength}`);
		} catch (error) {
			finishNativeBytePost(transferId, error instanceof Error ? error : new Error(String(error)));
		}
	});
}

async function handleNativeByteWebViewMessage(
	event: NativeWebViewMessageEvent,
	webview: NativeByteWebView,
): Promise<void> {
	if (typeof event.data === "string") {
		if (!event.data.startsWith(NativeByteAckPrefix)) return;
		const ack = event.data.slice(NativeByteAckPrefix.length).split(":");
		if (ack.length >= 2)
			finishNativeBytePost(
				ack[0],
				ack[1] === "ok"
					? undefined
					: new Error(`Native adapter rejected the byte transfer${ack[2] ? `: ${ack[2]}` : "."}`),
			);
		return;
	}

	if (!isObject(event.data) || event.data.__infiniframeNativeBytes !== true)
		return;
	const transferId = typeof event.data.transferId === "string" ? event.data.transferId : "";
	const direction = event.data.direction;
	const handle = event.additionalObjects?.[0] as FileSystemFileHandle | undefined;
	if (!transferId || !handle) return;

	if (direction === "toPage") {
		try {
			const file = await handle.getFile();
			const bytes = new Uint8Array(await file.arrayBuffer());
			const declaredLength = Number(event.data.length);
			if (!Number.isSafeInteger(declaredLength) || declaredLength < 0 || declaredLength !== bytes.length)
				throw new RangeError("Native byte-file payload length is invalid.");
			const payload = bytes.slice();
			for (const callback of receiveBytesCallbacks) callback(payload);
			webview.postMessage?.(`${NativeByteReleasePrefix}${transferId}`);
		} catch (error) {
			webview.postMessage?.(`${NativeByteReleasePrefix}${transferId}`);
			console.error("Could not receive native byte-file payload.", error);
		}
		return;
	}

	if (direction !== "fromPage") return;
	const pending = pendingNativeBytePosts.get(transferId);
	if (!pending) {
		webview.postMessage?.(`${NativeByteFailedPrefix}${transferId}`);
		return;
	}
	try {
		const fileHandle = handle as FileSystemFileHandle & {
			queryPermission(options: { mode: "readwrite" }): Promise<PermissionState>;
		};
		const permission = await fileHandle.queryPermission({ mode: "readwrite" });
		if (permission !== "granted")
			throw new Error(`Native byte-file write permission is ${permission}.`);
		const writable = await fileHandle.createWritable();
		await writable.write(pending.bytes.slice().buffer as ArrayBuffer);
		await writable.close();
		webview.postMessage?.(`${NativeByteCompletePrefix}${transferId}`);
	} catch (error) {
		webview.postMessage?.(`${NativeByteFailedPrefix}${transferId}`);
		finishNativeBytePost(
			transferId,
			error instanceof Error ? error : new Error(String(error)),
		);
	}
}

function finishNativeBytePost(transferId: string, error?: Error): void {
	const pending = pendingNativeBytePosts.get(transferId);
	if (!pending) return;
	pendingNativeBytePosts.delete(transferId);
	pendingNativeByteBytes -= pending.bytes.byteLength;
	window.clearTimeout(pending.timeout);
	if (error) pending.reject(error);
	else pending.resolve();
}

function createNativeByteTransferId(): string {
	const bytes = new Uint8Array(16);
	globalThis.crypto.getRandomValues(bytes);
	return Array.from(bytes, (byte) => byte.toString(16).padStart(2, "0")).join("");
}

function copyBytePayload(payload: ArrayBuffer | ArrayBufferView): Uint8Array {
	if (payload instanceof ArrayBuffer) return new Uint8Array(payload.slice(0));
	if (ArrayBuffer.isView(payload))
		return new Uint8Array(payload.buffer, payload.byteOffset, payload.byteLength).slice();
	throw new TypeError("Binary web message must be an ArrayBuffer or ArrayBufferView.");
}

function getUtf8ByteCount(message: string): number {
	return new TextEncoder().encode(message).length;
}

/**
 * Type guard that checks whether a value is a non-null object.
 *
 * @param value - The value to check.
 * @returns `true` if the value is a non-null object.
 */
function isObject(value: unknown): value is Record<string, unknown> {
	return typeof value === "object" && value !== null;
}

/**
 * Type guard that checks whether a value has the shape of a get-message response payload.
 *
 * @param value - The value to check.
 * @returns `true` if the value matches the expected response payload shape.
 */
function isGetMessageResponsePayload(value: unknown): value is {
	requestId: string;
	success: boolean;
	data?: string;
	error?: string;
} {
	return (
		isObject(value)
		&& typeof value.requestId === "string"
		&& typeof value.success === "boolean"
		&& (value.data === undefined || typeof value.data === "string")
		&& (value.error === undefined || typeof value.error === "string")
	);
}
