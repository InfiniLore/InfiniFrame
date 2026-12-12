/**
 * Native host bridge contract. Defines the interface for the WebView2/WebKit native host object.
 * @module InfiniFrameHostBridge
 */

// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
import type { InteropEnvelopeV1 } from "./EnvelopeProtocol";

// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------

/**
 * Interface for the native host object injected by the WebView2 or WebKit runtime.
 * Provides the low-level communication primitives used by the messaging layer.
 */
export interface InfiniFrameHostBridge {
	/**
	 * Posts an application message to the native host.
	 * Application messages must be a v2 envelope object or a string containing its
	 * serialized JSON. Raw strings are reserved for internal transports such as Blazor;
	 * an arbitrary string is not an application message and will not be routed to a
	 * registered Post/Get handler.
	 * @param envelope - A v2 envelope object or its serialized JSON.
	 */
	postData(envelope: InteropEnvelopeV1 | string): void;

	/**
	 * Posts raw UTF-8 text to the native host without wrapping or base64-encoding its payload.
	 * Use an application-defined header in the text when routing metadata is needed.
	 * @param message - The complete raw message text.
	 */
	postText(message: string): void;

	/**
	 * Posts arbitrary bytes to the host. Bytes are copied and internally framed; the
	 * string-only native WebView adapters currently use a versioned base64 fallback.
	 */
	postBytes(message: ArrayBuffer | ArrayBufferView): Promise<void>;

	/**
	 * Registers a callback that receives messages from the native host.
	 * @param callback - Function invoked with each incoming message string.
	 */
	receiveCallback(callback: (message: string) => void): void;

	/**
	 * Registers for byte messages from the host without changing the string callback contract.
	 * The completed Uint8Array is shared among callbacks for that delivery; copy it before
	 * mutating when independent mutable ownership is needed.
	 */
	receiveBytesCallback(callback: (message: Uint8Array) => void): () => void;

	/**
	 * Sends a Get request to the host and returns a promise resolving to the response.
	 * Only available on hosts that support async request/response (e.g. WebView2).
	 * @param message - A v2 Get envelope object, its serialized JSON, or a message ID.
	 * @returns The host's response as a string.
	 */
	getDataAsync?(message: InteropEnvelopeV1 | string): Promise<string>;
}
