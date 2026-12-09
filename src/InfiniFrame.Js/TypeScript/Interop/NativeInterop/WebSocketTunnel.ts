/**
 * Opt-in WebSocket facade backed by the in-process ASP.NET Core TestServer message tunnel.
 * The native scheme handler itself still does not implement WebSocket upgrades.
 */
import {
	registerInternalWebMessageHandler,
} from "./NativeInteropBridge";
import type { InfiniFrameSetup } from "../../Contracts";

export const InProcessWebSocketTunnelEnableMessage =
	"__infiniframe:websocket-tunnel:enable:v1";
export const InProcessWebSocketTunnelReadyMessage =
	"__infiniframe:websocket-tunnel:ready:v1";
export const InProcessWebSocketTunnelPrefix =
	"__infiniframe:websocket-tunnel:v1\n";

interface WebSocketTunnelFrame {
	type: "open" | "send" | "close" | "message" | "error" | "ack" | "received";
	id: string;
	url?: string;
	protocols?: string[];
	protocol?: string;
	code?: number;
	reason?: string;
	wasClean?: boolean;
	messageId?: string;
	fragmentIndex?: number;
	opcode?: "text" | "binary";
	end?: boolean;
	byteCount?: number;
}

interface IncomingMessage {
	opcode: "text" | "binary";
	nextFragmentIndex: number;
	byteLength: number;
	parts: Array<string | Uint8Array>;
}

interface PendingFragmentAck {
	resolve: () => void;
	reject: (error: unknown) => void;
}

const sockets = new Map<string, InProcessWebSocket>();
let proxiedWebSocket: typeof WebSocket | undefined;
const MaximumWebSocketMessageBytes = 256 * 1024 * 1024;
const MaximumTunnelFragmentBytes = 24 * 1024;

/**
 * Installs the internal control-message receiver. The WebSocket constructor is patched only after the
 * in-process host explicitly enables the tunnel, so regular windows keep the platform WebSocket unchanged.
 */
export function installInProcessWebSocketTunnelSupport(setup: InfiniFrameSetup): void {
	if (setup.inProcessWebSocketTunnelSupportInitialized) return;
	setup.inProcessWebSocketTunnelSupportInitialized = true;
	registerInternalWebMessageHandler(handleInternalMessage);
	window.infiniframe?.host?.postText?.(InProcessWebSocketTunnelReadyMessage);
}

function handleInternalMessage(message: string): boolean {
	if (message === InProcessWebSocketTunnelEnableMessage) {
		enableWebSocketTunnel();
		return true;
	}
	if (!message.startsWith(InProcessWebSocketTunnelPrefix)) return false;

	const separator = message.indexOf("\n", InProcessWebSocketTunnelPrefix.length);
	if (separator < 0) return true;

	try {
		const header = JSON.parse(
			message.slice(InProcessWebSocketTunnelPrefix.length, separator),
		) as WebSocketTunnelFrame;
		const body = message.slice(separator + 1);
		if (!header || typeof header.id !== "string" || typeof header.type !== "string")
			return true;

		sockets.get(header.id)?.accept(header, body);
	} catch (error) {
		console.warn("Rejected malformed in-process WebSocket tunnel message.", error);
	}
	return true;
}

function enableWebSocketTunnel(): void {
	if (proxiedWebSocket) return;
	const NativeWebSocket = window.WebSocket;
	if (!NativeWebSocket) return;

	Object.setPrototypeOf(InProcessWebSocket.prototype, NativeWebSocket.prototype);
	proxiedWebSocket = new Proxy(NativeWebSocket, {
		construct(target, argumentsList, newTarget) {
			const endpoint = getInProcessEndpoint(argumentsList[0]);
			if (!endpoint)
				return Reflect.construct(target, argumentsList, newTarget);

			const protocols = normalizeProtocols(argumentsList[1]);
			return new InProcessWebSocket(endpoint, protocols) as unknown as WebSocket;
		},
	}) as typeof WebSocket;

	window.WebSocket = proxiedWebSocket;
}

function getInProcessEndpoint(input: unknown): string | undefined {
	if (typeof input !== "string" && !(input instanceof URL)) return undefined;

	try {
		const pageUrl = new URL(window.location.href);
		const endpoint = new URL(String(input), pageUrl);
		const isLocalWebSocket = endpoint.protocol === "ws:" || endpoint.protocol === "wss:";
		const isLocalHttp = endpoint.protocol === "http:" || endpoint.protocol === "https:";
		const isPageScheme = endpoint.protocol === pageUrl.protocol;
		if ((!isLocalWebSocket && !isLocalHttp && !isPageScheme)
			|| endpoint.hostname.toLowerCase() !== pageUrl.hostname.toLowerCase()
			|| (endpoint.port !== "" && endpoint.port !== pageUrl.port))
			return undefined;

		return `ws://${pageUrl.hostname}${endpoint.pathname}${endpoint.search}`;
	} catch {
		return undefined;
	}
}

function normalizeProtocols(value: unknown): string[] {
	if (value === undefined) return [];
	const protocols = typeof value === "string" ? [value] : value;
	if (!Array.isArray(protocols) || !protocols.every((protocol) => typeof protocol === "string"))
		throw new TypeError("WebSocket protocols must be a string or an array of strings.");
	if (new Set(protocols).size !== protocols.length)
		throw new DOMException("WebSocket protocols must not contain duplicates.", "SyntaxError");
	if (!protocols.every((protocol) => /^[!#$%&'*+\-.^_`|~0-9A-Za-z]+$/u.test(protocol)))
		throw new DOMException("A WebSocket protocol contains invalid characters.", "SyntaxError");
	return protocols as string[];
}

class InProcessWebSocket extends EventTarget {
	public static readonly CONNECTING = 0;
	public static readonly OPEN = 1;
	public static readonly CLOSING = 2;
	public static readonly CLOSED = 3;

	public readonly CONNECTING = 0;
	public readonly OPEN = 1;
	public readonly CLOSING = 2;
	public readonly CLOSED = 3;
	public readonly url: string;
	public readonly extensions = "";
	public protocol = "";
	public binaryType: BinaryType = "blob";
	public onopen: ((this: WebSocket, event: Event) => unknown) | null = null;
	public onmessage: ((this: WebSocket, event: MessageEvent) => unknown) | null = null;
	public onerror: ((this: WebSocket, event: Event) => unknown) | null = null;
	public onclose: ((this: WebSocket, event: CloseEvent) => unknown) | null = null;

	private _readyState = InProcessWebSocket.CONNECTING;
	private _bufferedAmount = 0;
	private _sendQueue: Promise<void> = Promise.resolve();
	private readonly _incomingMessages = new Map<string, IncomingMessage>();
	private readonly _pendingFragmentAcks = new Map<string, PendingFragmentAck>();

	public constructor(url: string, protocols: string[]) {
		super();
		this.url = url;
		this.connectionId = createId();
		sockets.set(this.connectionId, this);
		this.post({
			type: "open",
			id: this.connectionId,
			url,
			protocols,
		});
	}

	private readonly connectionId: string;

	public get readyState(): number {
		return this._readyState;
	}

	public get bufferedAmount(): number {
		return this._bufferedAmount;
	}

	public send(data: string | ArrayBufferLike | Blob | ArrayBufferView): void {
		if (this._readyState === InProcessWebSocket.CONNECTING)
			throw new DOMException("WebSocket is not open yet.", "InvalidStateError");
		if (this._readyState !== InProcessWebSocket.OPEN) return;

		const byteCount = getByteLength(data);
		if (byteCount > MaximumWebSocketMessageBytes - this._bufferedAmount)
			throw new DOMException("The in-process WebSocket send buffer is limited to 256 MiB.", "QuotaExceededError");
		this._bufferedAmount += byteCount;
		this._sendQueue = this._sendQueue.then(async () => {
			if (this._readyState !== InProcessWebSocket.OPEN) return;
			const messageId = createId();
			let index = 0;
			for await (const fragment of iteratePayload(data)) {
				await this.postAndWaitForAck(
					{
						type: "send",
						id: this.connectionId,
						messageId,
						fragmentIndex: index,
						opcode: fragment.opcode,
						end: fragment.end,
					},
					fragment.body,
				);
				index++;
			}
		}).catch((error: unknown) => this.fail(error));
	}

	public close(code = 1000, reason = ""): void {
		if (code !== 1000 && (code < 3000 || code > 4999))
			throw new DOMException("The WebSocket close code is invalid.", "InvalidAccessError");
		if (new TextEncoder().encode(reason).length > 123)
			throw new DOMException("The WebSocket close reason exceeds 123 UTF-8 bytes.", "SyntaxError");
		if (this._readyState >= InProcessWebSocket.CLOSING) return;

		this._readyState = InProcessWebSocket.CLOSING;
		this.post({
			type: "close",
			id: this.connectionId,
			code,
			reason,
		});
	}

	public accept(header: WebSocketTunnelFrame, body: string): void {
		switch (header.type) {
			case "open":
				if (this._readyState !== InProcessWebSocket.CONNECTING) return;
				this.protocol = header.protocol ?? "";
				this._readyState = InProcessWebSocket.OPEN;
				this.emit("open", new Event("open"));
				return;
			case "message":
				this.acceptMessageFragment(header, body);
				return;
			case "ack":
				this.acceptSendAck(header);
				return;
			case "error":
				this.fail(new Error(header.reason ?? "In-process WebSocket tunnel failed."));
				return;
			case "close":
				this.finishClose(header.code ?? 1000, header.reason ?? "", header.wasClean ?? true);
				return;
		}
	}

	private acceptMessageFragment(header: WebSocketTunnelFrame, body: string): void {
		if (!header.messageId || !header.opcode || !Number.isInteger(header.fragmentIndex)
			|| typeof header.end !== "boolean") return;
		let message = this._incomingMessages.get(header.messageId);
		if (!message) {
			if (header.fragmentIndex !== 0) return;
			message = { opcode: header.opcode, nextFragmentIndex: 0, byteLength: 0, parts: [] };
			this._incomingMessages.set(header.messageId, message);
		}
		if (message.opcode !== header.opcode || message.nextFragmentIndex !== header.fragmentIndex) {
			this._incomingMessages.delete(header.messageId);
			this.fail(new Error("WebSocket tunnel message type changed between fragments."));
			return;
		}
		const part = header.opcode === "binary" ? decodeBase64(body) : body;
		message.byteLength += header.opcode === "binary"
			? (part as Uint8Array).byteLength
			: getByteLength(part as string);
		if (message.byteLength > MaximumWebSocketMessageBytes) {
			this._incomingMessages.delete(header.messageId);
			this.fail(new Error("The in-process WebSocket message exceeded the 256 MiB limit."));
			return;
		}
		message.parts.push(part);
		message.nextFragmentIndex++;
		this.post({
			type: "received",
			id: this.connectionId,
			messageId: header.messageId,
			fragmentIndex: header.fragmentIndex,
		});
		if (!header.end) return;

		this._incomingMessages.delete(header.messageId);
		const data = message.opcode === "text"
			? (message.parts as string[]).join("")
			: this.createBinaryMessage(message.parts as Uint8Array[]);
		this.emit("message", new MessageEvent("message", { data }));
	}

	private postAndWaitForAck(header: WebSocketTunnelFrame, body: string): Promise<void> {
		const key = `${header.messageId}:${header.fragmentIndex}`;
		return new Promise<void>((resolve, reject) => {
			this._pendingFragmentAcks.set(key, { resolve, reject });
			try {
				this.post(header, body);
			} catch (error) {
				this._pendingFragmentAcks.delete(key);
				reject(error);
			}
		});
	}

	private acceptSendAck(header: WebSocketTunnelFrame): void {
		if (!header.messageId || !Number.isInteger(header.fragmentIndex)) return;
		const key = `${header.messageId}:${header.fragmentIndex}`;
		const pending = this._pendingFragmentAcks.get(key);
		if (!pending) return;
		this._pendingFragmentAcks.delete(key);
		this._bufferedAmount = Math.max(0, this._bufferedAmount - (header.byteCount ?? 0));
		pending.resolve();
	}

	private createBinaryMessage(parts: Uint8Array[]): ArrayBuffer | Blob {
		const length = parts.reduce((total, part) => total + part.length, 0);
		const combined = new Uint8Array(length);
		let offset = 0;
		for (const part of parts) {
			combined.set(part, offset);
			offset += part.length;
		}
		return this.binaryType === "arraybuffer" ? combined.buffer : new Blob([combined]);
	}

	private finishClose(code: number, reason: string, wasClean: boolean): void {
		if (this._readyState === InProcessWebSocket.CLOSED) return;
		this._readyState = InProcessWebSocket.CLOSED;
		this._bufferedAmount = 0;
		this.rejectPendingAcks(new Error("WebSocket closed before queued data was sent."));
		sockets.delete(this.connectionId);
		this.emit(
			"close",
			new CloseEvent("close", {
				code,
				reason,
				wasClean,
			}),
		);
	}

	private fail(error: unknown): void {
		if (this._readyState === InProcessWebSocket.CLOSED) return;
		try {
			this.post({
				type: "close",
				id: this.connectionId,
				code: 3000,
				reason: "Tunnel closed after a transport error.",
			});
		} catch {
			// A failed native bridge cannot receive cleanup.
		}
		this._readyState = InProcessWebSocket.CLOSED;
		this._bufferedAmount = 0;
		this.rejectPendingAcks(error);
		sockets.delete(this.connectionId);
		this.emit("error", new ErrorEvent("error", { error, message: String(error) }));
		this.emit("close", new CloseEvent("close", { code: 1006, wasClean: false }));
	}

	private rejectPendingAcks(error: unknown): void {
		for (const pending of this._pendingFragmentAcks.values())
			pending.reject(error);
		this._pendingFragmentAcks.clear();
	}

	private emit(type: "open" | "message" | "error" | "close", event: Event): void {
		const propertyHandler = type === "open" ? this.onopen
			: type === "message" ? this.onmessage
				: type === "error" ? this.onerror
					: this.onclose;
		if (propertyHandler)
			propertyHandler.call(this as unknown as WebSocket, event as never);
		this.dispatchEvent(event);
	}

	private post(header: WebSocketTunnelFrame, body = ""): void {
		const host = window.infiniframe?.host;
		if (!host?.postText)
			throw new Error("The native raw-text message bridge is unavailable.");
		host.postText(`${InProcessWebSocketTunnelPrefix}${JSON.stringify(header)}\n${body}`);
	}
}

async function* iteratePayload(
	data: string | ArrayBufferLike | Blob | ArrayBufferView,
): AsyncGenerator<{ opcode: "text" | "binary"; body: string; end: boolean }> {
	if (typeof data === "string") {
		if (data.length === 0) {
			yield { opcode: "text", body: "", end: true };
			return;
		}
		let current = "";
		let currentBytes = 0;
		const iterator = data[Symbol.iterator]();
		let next = iterator.next();
		while (!next.done) {
			const character = next.value;
			const characterBytes = getByteLength(character);
			if (currentBytes + characterBytes > MaximumTunnelFragmentBytes && current.length > 0) {
				const chunk = current;
				current = "";
				currentBytes = 0;
				yield { opcode: "text", body: chunk, end: false };
			}
			current += character;
			currentBytes += characterBytes;
			next = iterator.next();
		}
		yield { opcode: "text", body: current, end: true };
		return;
	}

	const byteLength = getByteLength(data);
	if (data instanceof Blob) {
		if (byteLength === 0) {
			yield { opcode: "binary", body: "", end: true };
			return;
		}
		for (let offset = 0; offset < byteLength; offset += MaximumTunnelFragmentBytes) {
			const end = Math.min(offset + MaximumTunnelFragmentBytes, byteLength);
			const bytes = new Uint8Array(await data.slice(offset, end).arrayBuffer());
			yield { opcode: "binary", body: encodeBase64(bytes), end: end === byteLength };
		}
		return;
	}

	let bytes: Uint8Array;
	if (data instanceof ArrayBuffer)
		bytes = new Uint8Array(data);
	else if (ArrayBuffer.isView(data))
		bytes = new Uint8Array(data.buffer, data.byteOffset, data.byteLength);
	else
		bytes = new Uint8Array(data as ArrayBufferLike);
	if (bytes.byteLength === 0) {
		yield { opcode: "binary", body: "", end: true };
		return;
	}
	for (let offset = 0; offset < bytes.byteLength; offset += MaximumTunnelFragmentBytes) {
		const end = Math.min(offset + MaximumTunnelFragmentBytes, bytes.byteLength);
		yield {
			opcode: "binary",
			body: encodeBase64(bytes.subarray(offset, end)),
			end: end === bytes.byteLength,
		};
	}
}

function getByteLength(data: string | ArrayBufferLike | Blob | ArrayBufferView): number {
	if (typeof data === "string") {
		let total = 0;
		for (const character of data) {
			const codePoint = character.codePointAt(0)!;
			total += codePoint <= 0x7f ? 1 : codePoint <= 0x7ff ? 2 : codePoint <= 0xffff ? 3 : 4;
		}
		return total;
	}
	if (data instanceof Blob) return data.size;
	if (data instanceof ArrayBuffer) return data.byteLength;
	if (ArrayBuffer.isView(data)) return data.byteLength;
	return (data as ArrayBufferLike).byteLength;
}

function encodeBase64(bytes: Uint8Array): string {
	let binary = "";
	for (let offset = 0; offset < bytes.length; offset += 0x8000)
		binary += String.fromCharCode(...bytes.subarray(offset, Math.min(offset + 0x8000, bytes.length)));
	return btoa(binary);
}

function decodeBase64(value: string): Uint8Array {
	const binary = atob(value);
	const bytes = new Uint8Array(binary.length);
	for (let index = 0; index < binary.length; index++) bytes[index] = binary.charCodeAt(index);
	return bytes;
}

function createId(): string {
	const cryptoApi = globalThis.crypto as Crypto & { randomUUID?: () => string };
	if (typeof cryptoApi.randomUUID === "function")
		return cryptoApi.randomUUID().replace(/-/g, "");
	const bytes = new Uint8Array(16);
	cryptoApi.getRandomValues(bytes);
	return Array.from(bytes, (byte) => byte.toString(16).padStart(2, "0")).join("");
}

