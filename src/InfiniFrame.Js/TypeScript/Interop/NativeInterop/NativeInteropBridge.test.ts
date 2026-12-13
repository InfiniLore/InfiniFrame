// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
	deleteTestProperty,
	getTestWindow,
	requireValue,
	type TestInfiniFrame,
} from "../../_testHelpers";
import type { InfiniFrameSetup } from "../../Contracts";
import {
	InteropMessageMaxSizeBytes,
	InteropMessageMinSizeBytes,
	setInteropMessageMaxSizeBytes,
} from "../EnvelopeProtocol/InteropEnvelopeProtocol";
import {
	createMessageChunks,
	MessageChunkReassembler,
} from "../EnvelopeProtocol/MessageChunkTransport";
import {
	createRawMessageChunks,
	RawMessageChunkReassembler,
} from "../EnvelopeProtocol/RawMessageChunkTransport";
import {
	installNativeInteropBridge,
	resetNativeInteropBridgeState,
} from "./NativeInteropBridge";

// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
function invokeInvalidHostPayload(
	postData: (payload: never) => void,
	payload: unknown,
): void {
	(postData as (payload: unknown) => void)(payload);
}

describe("NativeInteropBridge", () => {
	let setup: InfiniFrameSetup;

	beforeEach(() => {
		setup = createSetup();
		const testWindow = getTestWindow();
		deleteTestProperty(testWindow, "infiniframe");
		deleteTestProperty(testWindow, "chrome");
		deleteTestProperty(testWindow, "webkit");
		deleteTestProperty(testWindow, "__infiniframe_native_byte_platform");
		resetNativeInteropBridgeState();
		vi.restoreAllMocks();
	});

	afterEach(() => setInteropMessageMaxSizeBytes(InteropMessageMaxSizeBytes));

	describe("initialization guard", () => {
		it("does nothing if already initialized", () => {
			setup.nativeInteropBridgeInitialized = true;
			installNativeInteropBridge(setup);
			expect(getTestWindow().infiniframe).toBeUndefined();
		});

		it("sets nativeInteropBridgeInitialized to true", () => {
			installNativeInteropBridge(setup);
			expect(setup.nativeInteropBridgeInitialized).toBe(true);
		});

		it("creates window.infiniframe if missing", () => {
			installNativeInteropBridge(setup);
			expect(window.infiniframe).toBeDefined();
		});

		it("preserves existing window.infiniframe properties", () => {
			getTestWindow().infiniframe = { existing: true };
			installNativeInteropBridge(setup);
			expect(getTestWindow().infiniframe.existing).toBe(true);
		});
	});

	describe("postData - string payload", () => {
		it("dispatches string payload via existing postData", () => {
			const existingPostData = vi.fn();
			getTestWindow().infiniframe = {
				host: { postData: existingPostData, receiveCallback: vi.fn() },
			} as unknown as TestInfiniFrame;

			installNativeInteropBridge(setup);
			requireValue(window.infiniframe.host).postData("hello world");

			expect(existingPostData).toHaveBeenCalledWith("hello world");
		});

		it("ignores empty string payload", () => {
			const existingPostData = vi.fn();
			const warnSpy = vi.spyOn(console, "warn").mockImplementation(() => {});
			getTestWindow().infiniframe = {
				host: { postData: existingPostData, receiveCallback: vi.fn() },
			} as unknown as TestInfiniFrame;

			installNativeInteropBridge(setup);
			requireValue(window.infiniframe.host).postData("   ");

			expect(existingPostData).not.toHaveBeenCalled();
			expect(warnSpy).toHaveBeenCalledWith(
				"Ignoring empty host bridge payload.",
			);
			warnSpy.mockRestore();
		});

		it("falls back to chrome.webview.postMessage when no existing bridge", () => {
			const postData = vi.fn();
			window.chrome = {
				webview: { postMessage: postData, addEventListener: vi.fn() },
			} as unknown as Window["chrome"];

			installNativeInteropBridge(setup);
			requireValue(window.infiniframe.host).postData("test message");

			expect(postData).toHaveBeenCalledWith("test message");
		});

		it("falls back to webKit when no chrome.webview", () => {
			const postData = vi.fn();
			window.webkit = {
				messageHandlers: { infiniFrameInterop: { postMessage: postData } },
			} as unknown as Window["webkit"];

			installNativeInteropBridge(setup);
			requireValue(window.infiniframe.host).postData("test message");

			expect(postData).toHaveBeenCalledWith("test message");
		});

		it("warns when no platform transport available", () => {
			const warnSpy = vi.spyOn(console, "warn").mockImplementation(() => {});
			getTestWindow().infiniframe = { host: { receiveCallback: vi.fn() } };

			installNativeInteropBridge(setup);
			requireValue(window.infiniframe.host).postData("test");

			expect(warnSpy).toHaveBeenCalled();
			warnSpy.mockRestore();
		});

		it("falls back to platform when existing postData throws on string", () => {
			const existingPostData = vi.fn((payload: unknown) => {
				if (typeof payload === "string") throw new Error("No strings");
			});
			const chromePost = vi.fn();
			window.chrome = {
				webview: { postMessage: chromePost, addEventListener: vi.fn() },
			} as unknown as Window["chrome"];
			getTestWindow().infiniframe = {
				host: { postData: existingPostData, receiveCallback: vi.fn() },
			};

			installNativeInteropBridge(setup);
			requireValue(window.infiniframe.host).postData("hello");

			expect(chromePost).toHaveBeenCalledWith("hello");
		});
	});

	describe("postText - raw payload", () => {
		it("sends chunk-framed raw UTF-8 text without base64 payloads", () => {
			// Arrange
			const postMessage = vi.fn();
			window.chrome = {
				webview: { postMessage, addEventListener: vi.fn() },
			} as unknown as Window["chrome"];
			installNativeInteropBridge(setup);
			const message = `ck:http\n{"method":"POST"}\n${"🙂é".repeat(40_000)}`;

			// Act
			requireValue(window.infiniframe.host).postText(message);
			const frames = postMessage.mock.calls.map(([frame]) => frame as string);
			const reassembler = new RawMessageChunkReassembler();
			const results = [...frames].reverse().map((frame) => reassembler.accept(frame));

			// Assert
			expect(frames.length).toBeGreaterThan(1);
			for (const frame of frames) {
				const prefix = "__infiniframe:raw-chunk:v1:";
				expect(frame.startsWith(prefix)).toBe(true);
				const separator = frame.indexOf("\n", prefix.length);
				const header = JSON.parse(frame.slice(prefix.length, separator)) as Record<string, unknown>;
				expect(header).not.toHaveProperty("data");
			}
			expect(results.find((result) => result.kind === "complete")).toEqual({
				kind: "complete",
				message,
			});
		});
	});

	describe("postBytes / receiveBytesCallback", () => {
		it("posts page bytes through a native writable file-handle transfer", async () => {
			const postMessage = vi.fn();
			let receiveNativeMessage: ((event: unknown) => void) | undefined;
			window.chrome = {
				webview: {
					postMessage,
					addEventListener: (_type: string, listener: (event: unknown) => void) => {
						receiveNativeMessage = listener;
					},
				},
			} as unknown as Window["chrome"];
			installNativeInteropBridge(setup);

			const input = new Uint8Array([9, 0, 255, 7]);
			const send = requireValue(window.infiniframe.host).postBytes(
				new DataView(input.buffer, 1, 2),
			);
			const request = postMessage.mock.calls[0][0] as string;
			expect(request).toMatch(/^__infiniframe:native-bytes:request:v1:/);
			const requestParts = request.split(":");
			const transferId = requestParts[requestParts.length - 2];
			expect(transferId).toBeDefined();

			const written: Uint8Array[] = [];
			const writable = {
				write: vi.fn(async (value: ArrayBuffer) => written.push(new Uint8Array(value).slice())),
				close: vi.fn(async () => {}),
			};
			requireValue(receiveNativeMessage)({
				data: {
					__infiniframeNativeBytes: true,
					direction: "fromPage",
					transferId,
				},
				additionalObjects: [{
					queryPermission: vi.fn(async () => "granted" as PermissionState),
					createWritable: vi.fn(async () => writable),
				}],
			});
			await vi.waitFor(() =>
				expect(postMessage).toHaveBeenCalledWith(
					`__infiniframe:native-bytes:complete:v1:${transferId}`,
				),
			);
			requireValue(receiveNativeMessage)({
				data: `__infiniframe:native-bytes:ack:v1:${transferId}:ok`,
			});
			await send;
			expect(written).toEqual([new Uint8Array([0, 255])]);
			expect(writable.close).toHaveBeenCalledOnce();
		});

		it("posts WebKitGTK bytes in a validated native envelope", () => {
			const postMessage = vi.fn();
			window.webkit = {
				messageHandlers: { infiniFrameInterop: { postMessage } },
			} as unknown as Window["webkit"];
			installNativeInteropBridge(setup);

			requireValue(window.infiniframe.host).postBytes(new Uint8Array([0, 255]));

			expect(postMessage).toHaveBeenCalledWith({
				__infiniframeBinaryV1: true,
				bytes: [0, 255],
			});
		});

		it("uses WKWebView's native property-list message body", () => {
			const postMessage = vi.fn();
			(window as Window & { __infiniframe_native_byte_platform?: string })
				.__infiniframe_native_byte_platform = "wkwebview";
			window.webkit = {
				messageHandlers: { infiniFrameInterop: { postMessage } },
			} as unknown as Window["webkit"];
			installNativeInteropBridge(setup);

			requireValue(window.infiniframe.host).postBytes(new Uint8Array([0, 255]));

			expect(postMessage).toHaveBeenCalledWith({
				__infiniframeBinaryV1: true,
				bytes: [0, 255],
			});
		});

		it("receives host byte file objects without delivering them to text callbacks", async () => {
			const postMessage = vi.fn();
			const nativeMessageListeners: Array<(event: unknown) => void> = [];
			window.chrome = {
				webview: {
					postMessage,
					addEventListener: (_type: string, listener: (event: unknown) => void) =>
						nativeMessageListeners.push(listener),
				},
			} as unknown as Window["chrome"];
			installNativeInteropBridge(setup);

			const textCallback = vi.fn();
			const bytesCallback = vi.fn();
			const host = requireValue(window.infiniframe.host);
			host.receiveBytesCallback(bytesCallback);
			host.receiveCallback(textCallback);
			const file = new File([new Uint8Array([0, 255])], "native-bytes.bin");
			requireValue(nativeMessageListeners[0])({
				data: {
					__infiniframeNativeBytes: true,
					direction: "toPage",
					transferId: "123",
					length: 2,
				},
				additionalObjects: [{
					getFile: vi.fn(async () => file),
				}],
			});
			await vi.waitFor(() =>
				expect(bytesCallback).toHaveBeenCalledWith(new Uint8Array([0, 255])),
			);

			expect(postMessage).toHaveBeenCalledWith("__infiniframe:native-bytes:release:v1:123");
			expect(textCallback).not.toHaveBeenCalled();
		});
	});

	describe("postData - envelope payload", () => {
		it("normalizes object envelopes to string for existing postData handlers", () => {
			const existingPostData = vi.fn();
			getTestWindow().infiniframe = {
				host: { postData: existingPostData, receiveCallback: vi.fn() },
			};

			installNativeInteropBridge(setup);
			requireValue(window.infiniframe.host).postData({
				id: "ping",
				command: "Post",
				data: "hello",
				version: 2,
			});

			expect(existingPostData).toHaveBeenCalledTimes(1);
			expect(existingPostData.mock.calls[0][0]).toBe(
				'{"id":"ping","command":"Post","data":"hello","version":2}',
			);
		});

		it("falls back to object payload when existing postData rejects string", () => {
			const existingPostData = vi.fn((payload: unknown) => {
				if (typeof payload === "string")
					throw new Error("String payloads not supported.");
			});
			getTestWindow().infiniframe = {
				host: { postData: existingPostData, receiveCallback: vi.fn() },
			};

			installNativeInteropBridge(setup);
			requireValue(window.infiniframe.host).postData({
				id: "ping",
				command: "Post",
				data: "hello",
				version: 2,
			});

			expect(existingPostData).toHaveBeenCalledTimes(2);
			expect(typeof existingPostData.mock.calls[0][0]).toBe("string");
			expect(existingPostData.mock.calls[1][0]).toEqual({
				id: "ping",
				command: "Post",
				data: "hello",
				version: 2,
			});
		});

		it("uses platform transport when no existing bridge callback", () => {
			const postData = vi.fn();
			window.chrome = {
				webview: { postMessage: postData, addEventListener: vi.fn() },
			} as unknown as Window["chrome"];

			installNativeInteropBridge(setup);
			requireValue(window.infiniframe.host).postData({
				id: "ping",
				command: "Post",
				data: "hello",
				version: 2,
			});

			expect(postData).toHaveBeenCalledTimes(1);
		});

		it("ignores envelope with empty id", () => {
			const existingPostData = vi.fn();
			const warnSpy = vi.spyOn(console, "warn").mockImplementation(() => {});
			getTestWindow().infiniframe = {
				host: { postData: existingPostData, receiveCallback: vi.fn() },
			} as unknown as TestInfiniFrame;

			installNativeInteropBridge(setup);
			requireValue(window.infiniframe.host).postData({
				id: "",
				command: "Post",
				version: 2,
			});

			expect(existingPostData).not.toHaveBeenCalled();
			warnSpy.mockRestore();
		});

		it("ignores null/non-object envelope", () => {
			const existingPostData = vi.fn();
			const warnSpy = vi.spyOn(console, "warn").mockImplementation(() => {});
			getTestWindow().infiniframe = {
				host: { postData: existingPostData, receiveCallback: vi.fn() },
			} as unknown as TestInfiniFrame;

			installNativeInteropBridge(setup);
			invokeInvalidHostPayload(
				requireValue(window.infiniframe.host).postData,
				null,
			);

			expect(existingPostData).not.toHaveBeenCalled();
			expect(warnSpy).toHaveBeenCalled();
			warnSpy.mockRestore();
		});

		it("preserves channel field in normalized envelope", () => {
			const existingPostData = vi.fn();
			getTestWindow().infiniframe = {
				host: { postData: existingPostData, receiveCallback: vi.fn() },
			} as unknown as TestInfiniFrame;

			installNativeInteropBridge(setup);
			requireValue(window.infiniframe.host).postData({
				id: "test",
				command: "Post",
				channel: "myChannel",
				version: 2,
			});

			const parsed = JSON.parse(existingPostData.mock.calls[0][0]);
			expect(parsed.channel).toBe("myChannel");
		});

		it("ignores empty channel string", () => {
			const existingPostData = vi.fn();
			getTestWindow().infiniframe = {
				host: { postData: existingPostData, receiveCallback: vi.fn() },
			} as unknown as TestInfiniFrame;

			installNativeInteropBridge(setup);
			requireValue(window.infiniframe.host).postData({
				id: "test",
				command: "Post",
				channel: "  ",
				version: 2,
			});

			const parsed = JSON.parse(existingPostData.mock.calls[0][0]);
			expect(parsed.channel).toBeUndefined();
		});
	});

	describe("receiveCallback", () => {
		it("registers existing receive callback", () => {
			const existingReceive = vi.fn();
			getTestWindow().infiniframe = {
				host: { postData: vi.fn(), receiveCallback: existingReceive },
			} as unknown as TestInfiniFrame;

			installNativeInteropBridge(setup);
			const cb = vi.fn();
			requireValue(window.infiniframe.host).receiveCallback(cb);

			expect(existingReceive).toHaveBeenCalled();
		});

		it("defines __infiniframe_dispatch on window for webkit path", () => {
			const alreadyDefined = "__infiniframe_dispatch" in window;
			window.webkit = {
				messageHandlers: { infiniFrameInterop: { postMessage: vi.fn() } },
			} as unknown as Window["webkit"];

			installNativeInteropBridge(setup);
			if (!alreadyDefined) {
				requireValue(window.infiniframe.host).receiveCallback(vi.fn());
			}

			expect(getTestWindow().__infiniframe_dispatch).toBeDefined();
			expect(typeof getTestWindow().__infiniframe_dispatch).toBe("function");
		});

		it("does NOT define __dispatchMessageCallback on window for webkit path", () => {
			const alreadyDefined = "__infiniframe_dispatch" in window;
			window.webkit = {
				messageHandlers: { infiniFrameInterop: { postMessage: vi.fn() } },
			} as unknown as Window["webkit"];

			installNativeInteropBridge(setup);
			if (!alreadyDefined) {
				requireValue(window.infiniframe.host).receiveCallback(vi.fn());
			}

			expect(getTestWindow().__dispatchMessageCallback).toBeUndefined();
		});

		it("dispatches messages to registered callbacks via __infiniframe_dispatch", () => {
			window.webkit = {
				messageHandlers: { infiniFrameInterop: { postMessage: vi.fn() } },
			} as unknown as Window["webkit"];

			installNativeInteropBridge(setup);
			const cb = vi.fn();
			try {
				requireValue(window.infiniframe.host).receiveCallback(cb);
			} catch {
				// __infiniframe_dispatch is non-configurable; re-register may throw on re-defineProperty.
				// The callback is still added to receiveCallbacks before the error.
			}

			requireValue(getTestWindow().__infiniframe_dispatch)("test-message");

			expect(cb).toHaveBeenCalledWith("test-message");
		});

		it("dispatches to multiple callbacks via __infiniframe_dispatch", () => {
			window.webkit = {
				messageHandlers: { infiniFrameInterop: { postMessage: vi.fn() } },
			} as unknown as Window["webkit"];

			installNativeInteropBridge(setup);
			const cb1 = vi.fn();
			const cb2 = vi.fn();
			try {
				requireValue(window.infiniframe.host).receiveCallback(cb1);
			} catch {
				/* non-configurable property */
			}
			try {
				requireValue(window.infiniframe.host).receiveCallback(cb2);
			} catch {
				/* non-configurable property */
			}

			requireValue(getTestWindow().__infiniframe_dispatch)(
				"multi-callback-message",
			);

			expect(cb1).toHaveBeenCalledWith("multi-callback-message");
			expect(cb2).toHaveBeenCalledWith("multi-callback-message");
		});

		it("delivers non-envelope host messages unchanged to raw subscribers", () => {
			const nativeMessageListeners: Array<(event: { data: string }) => void> = [];
			window.chrome = {
				webview: {
					postMessage: vi.fn(),
					addEventListener: vi.fn((_type: string, handler: (event: { data: string }) => void) => {
						nativeMessageListeners.push(handler);
					}),
				},
			} as unknown as Window["chrome"];

			installNativeInteropBridge(setup);
			const received = vi.fn();
			requireValue(window.infiniframe.host).receiveCallback(received);
			const nativeReceiver = nativeMessageListeners[0];
			if (!nativeReceiver) throw new Error("Native message listener was not attached.");
			const rawMessage = "ck:http\n{\"id\":1,\"method\":\"POST\"}\n{\"value\":42}";

			nativeReceiver({ data: rawMessage });

			expect(received).toHaveBeenCalledTimes(1);
			expect(received).toHaveBeenCalledWith(rawMessage);
		});

		it("reassembles raw host text before delivering it to raw subscribers", () => {
			// Arrange
			const nativeMessageListeners: Array<(event: { data: string }) => void> = [];
			window.chrome = {
				webview: {
					postMessage: vi.fn(),
					addEventListener: vi.fn((_type: string, handler: (event: { data: string }) => void) => {
						nativeMessageListeners.push(handler);
					}),
				},
			} as unknown as Window["chrome"];
			installNativeInteropBridge(setup);
			const received = vi.fn();
			requireValue(window.infiniframe.host).receiveCallback(received);
			const nativeReceiver = nativeMessageListeners[0];
			if (!nativeReceiver) throw new Error("Native message listener was not attached.");
			const rawMessage = `ck:http\n{"status":201}\n${"résultat🙂".repeat(12_000)}`;

			// Act
			for (const frame of createRawMessageChunks(rawMessage).reverse())
				nativeReceiver({ data: frame });

			// Assert
			expect(received).toHaveBeenCalledTimes(1);
			expect(received).toHaveBeenCalledWith(rawMessage);
		});
	});

	describe("getDataAsync", () => {
		it("returns promise rejection for invalid payload", async () => {
			getTestWindow().infiniframe = {
				host: { postData: vi.fn(), receiveCallback: vi.fn() },
			} as unknown as TestInfiniFrame;

			installNativeInteropBridge(setup);
			await expect(
				requireValue(requireValue(window.infiniframe.host).getDataAsync)(""),
			).rejects.toThrow("invalid");
		});

		it("returns promise rejection for empty string", async () => {
			getTestWindow().infiniframe = {
				host: { postData: vi.fn(), receiveCallback: vi.fn() },
			} as unknown as TestInfiniFrame;

			installNativeInteropBridge(setup);
			await expect(
				requireValue(requireValue(window.infiniframe.host).getDataAsync)("  "),
			).rejects.toThrow("invalid");
		});

		it("delegates to existing getDataAsync when available (sync result)", async () => {
			const existingGetData = vi.fn(() => "sync-result");
			getTestWindow().infiniframe = {
				host: {
					postData: vi.fn(),
					receiveCallback: vi.fn(),
					getDataAsync: existingGetData,
				},
			} as unknown as TestInfiniFrame;

			installNativeInteropBridge(setup);
			const result = await requireValue(
				requireValue(window.infiniframe.host).getDataAsync,
			)("test-message");

			expect(result).toBe("sync-result");
		});

		it("delegates to existing getDataAsync when available (promise result)", async () => {
			const existingGetData = vi.fn(() => Promise.resolve("async-result"));
			getTestWindow().infiniframe = {
				host: {
					postData: vi.fn(),
					receiveCallback: vi.fn(),
					getDataAsync: existingGetData,
				},
			} as unknown as TestInfiniFrame;

			installNativeInteropBridge(setup);
			const result = await requireValue(
				requireValue(window.infiniframe.host).getDataAsync,
			)("test-message");

			expect(result).toBe("async-result");
		});

		it("falls back when existing getDataAsync throws", async () => {
			const existingGetData = vi.fn(() => {
				throw new Error("bridge failed");
			});
			const chromePost = vi.fn();
			window.chrome = {
				webview: { postMessage: chromePost, addEventListener: vi.fn() },
			} as unknown as Window["chrome"];
			getTestWindow().infiniframe = {
				host: { receiveCallback: vi.fn(), getDataAsync: existingGetData },
			} as unknown as TestInfiniFrame;

			installNativeInteropBridge(setup);
			vi.useFakeTimers();
			const promise = requireValue(
				requireValue(window.infiniframe.host).getDataAsync,
			)("test");
			vi.advanceTimersByTime(11000);

			await expect(promise).rejects.toThrow();
			vi.useRealTimers();
		});

		it("sends get request envelope via postData", async () => {
			const postData = vi.fn();
			getTestWindow().infiniframe = {
				host: { postData, receiveCallback: vi.fn() },
			} as unknown as TestInfiniFrame;

			installNativeInteropBridge(setup);
			vi.useFakeTimers();
			const promise = requireValue(
				requireValue(window.infiniframe.host).getDataAsync,
			)({
				id: "test-envelope",
				version: 2,
			});
			vi.advanceTimersByTime(11000);

			expect(postData).toHaveBeenCalled();
			const envelope = JSON.parse(postData.mock.calls[0][0]);
			expect(envelope.command).toBe("Get");
			expect(envelope.requestId).toBeDefined();

			await expect(promise).rejects.toThrow();
			vi.useRealTimers();
		});

		it("parses JSON string as envelope for get request", async () => {
			const postData = vi.fn();
			getTestWindow().infiniframe = {
				host: { postData, receiveCallback: vi.fn() },
			} as unknown as TestInfiniFrame;

			installNativeInteropBridge(setup);
			vi.useFakeTimers();
			const promise = requireValue(
				requireValue(window.infiniframe.host).getDataAsync,
			)('{"id":"test","version":2}');
			vi.advanceTimersByTime(11000);

			const envelope = JSON.parse(postData.mock.calls[0][0]);
			expect(envelope.command).toBe("Get");
			expect(envelope.id).toBe("test");

			await expect(promise).rejects.toThrow();
			vi.useRealTimers();
		});

		it("treats plain string as message id for get request", async () => {
			const postData = vi.fn();
			getTestWindow().infiniframe = {
				host: { postData, receiveCallback: vi.fn() },
			} as unknown as TestInfiniFrame;

			installNativeInteropBridge(setup);
			vi.useFakeTimers();
			const promise = requireValue(
				requireValue(window.infiniframe.host).getDataAsync,
			)("my-message-id");
			vi.advanceTimersByTime(11000);

			const envelope = JSON.parse(postData.mock.calls[0][0]);
			expect(envelope.id).toBe("my-message-id");
			expect(envelope.command).toBe("Get");

			await expect(promise).rejects.toThrow();
			vi.useRealTimers();
		});

		it("times out when no response received", async () => {
			getTestWindow().infiniframe = {
				host: { postData: vi.fn(), receiveCallback: vi.fn() },
			} as unknown as TestInfiniFrame;

			installNativeInteropBridge(setup);
			vi.useFakeTimers();
			const promise = requireValue(
				requireValue(window.infiniframe.host).getDataAsync,
			)("test");
			vi.advanceTimersByTime(11000);

			await expect(promise).rejects.toThrow("Timed out");
			vi.useRealTimers();
		});

		it("resolves when response matches requestId", async () => {
			let receiveCallbackFn: ((msg: string) => void) | null = null;
			const receiveCallback = vi.fn((cb: (msg: string) => void) => {
				receiveCallbackFn = cb;
			});
			const postData = vi.fn();
			getTestWindow().infiniframe = {
				host: { postData, receiveCallback },
			} as unknown as TestInfiniFrame;

			installNativeInteropBridge(setup);

			const promise = requireValue(
				requireValue(window.infiniframe.host).getDataAsync,
			)("test");

			const envelope = JSON.parse(postData.mock.calls[0][0]);
			const requestId = envelope.requestId;

			const response = JSON.stringify({
				id: "__infiniframe:get:response",
				command: "Post",
				data: JSON.stringify({ requestId, success: true, data: "result-data" }),
				version: 2,
			});
			requireValue<(msg: string) => void>(receiveCallbackFn)(response);

			const result = await promise;
			expect(result).toBe("result-data");
		});

		it("rejects when response indicates failure", async () => {
			let receiveCallbackFn: ((msg: string) => void) | null = null;
			const receiveCallback = vi.fn((cb: (msg: string) => void) => {
				receiveCallbackFn = cb;
			});
			const postData = vi.fn();
			getTestWindow().infiniframe = {
				host: { postData, receiveCallback },
			} as unknown as TestInfiniFrame;

			installNativeInteropBridge(setup);

			const promise = requireValue(
				requireValue(window.infiniframe.host).getDataAsync,
			)("test");

			const envelope = JSON.parse(postData.mock.calls[0][0]);
			const requestId = envelope.requestId;

			const response = JSON.stringify({
				id: "__infiniframe:get:response",
				command: "Post",
				data: JSON.stringify({
					requestId,
					success: false,
					error: "host error",
				}),
				version: 2,
			});
			requireValue<(msg: string) => void>(receiveCallbackFn)(response);

			await expect(promise).rejects.toThrow("host error");
		});

		it("ignores response with wrong requestId", async () => {
			let receiveCallbackFn: ((msg: string) => void) | null = null;
			const receiveCallback = vi.fn((cb: (msg: string) => void) => {
				receiveCallbackFn = cb;
			});
			const postData = vi.fn();
			getTestWindow().infiniframe = {
				host: { postData, receiveCallback },
			} as unknown as TestInfiniFrame;

			installNativeInteropBridge(setup);

			vi.useFakeTimers();
			const promise = requireValue(
				requireValue(window.infiniframe.host).getDataAsync,
			)("test");

			const response = JSON.stringify({
				id: "__infiniframe:get:response",
				command: "Post",
				data: JSON.stringify({
					requestId: "wrong-id",
					success: true,
					data: "data",
				}),
				version: 2,
			});
			requireValue<(msg: string) => void>(receiveCallbackFn)(response);

			vi.advanceTimersByTime(11000);
			await expect(promise).rejects.toThrow("Timed out");
			vi.useRealTimers();
		});

		it("ignores response with invalid JSON payload", async () => {
			let receiveCallbackFn: ((msg: string) => void) | null = null;
			const receiveCallback = vi.fn((cb: (msg: string) => void) => {
				receiveCallbackFn = cb;
			});
			const postData = vi.fn();
			getTestWindow().infiniframe = {
				host: { postData, receiveCallback },
			} as unknown as TestInfiniFrame;

			installNativeInteropBridge(setup);

			vi.useFakeTimers();
			const promise = requireValue(
				requireValue(window.infiniframe.host).getDataAsync,
			)("test");

			const response = JSON.stringify({
				id: "__infiniframe:get:response",
				command: "Post",
				data: "not-valid-json{{{",
				version: 2,
			});
			requireValue<(msg: string) => void>(receiveCallbackFn)(response);

			vi.advanceTimersByTime(11000);
			await expect(promise).rejects.toThrow("Timed out");
			vi.useRealTimers();
		});

		it("ignores response with missing data field", async () => {
			let receiveCallbackFn: ((msg: string) => void) | null = null;
			const receiveCallback = vi.fn((cb: (msg: string) => void) => {
				receiveCallbackFn = cb;
			});
			const postData = vi.fn();
			getTestWindow().infiniframe = {
				host: { postData, receiveCallback },
			} as unknown as TestInfiniFrame;

			installNativeInteropBridge(setup);

			const promise = requireValue<(message: string) => Promise<string>>(
				requireValue(window.infiniframe.host).getDataAsync,
			)("test");

			const envelope = JSON.parse(postData.mock.calls[0][0]);
			const requestId = envelope.requestId;

			const response = JSON.stringify({
				id: "__infiniframe:get:response",
				command: "Post",
				data: JSON.stringify({ requestId, success: true }),
				version: 2,
			});
			requireValue<(msg: string) => void>(receiveCallbackFn)(response);

			const result = await promise;
			expect(result).toBe("");
		});

		it("rejects when payload has wrong shape", async () => {
			let receiveCallbackFn: ((msg: string) => void) | null = null;
			const receiveCallback = vi.fn((cb: (msg: string) => void) => {
				receiveCallbackFn = cb;
			});
			const postData = vi.fn();
			getTestWindow().infiniframe = {
				host: { postData, receiveCallback },
			} as unknown as TestInfiniFrame;

			installNativeInteropBridge(setup);

			vi.useFakeTimers();
			const promise = requireValue(
				requireValue(window.infiniframe.host).getDataAsync,
			)("test");

			const response = JSON.stringify({
				id: "__infiniframe:get:response",
				command: "Post",
				data: JSON.stringify({ notRequestId: true }),
				version: 2,
			});
			requireValue<(msg: string) => void>(receiveCallbackFn)(response);

			vi.advanceTimersByTime(11000);
			await expect(promise).rejects.toThrow("Timed out");
			vi.useRealTimers();
		});
	});

	describe("large message transport", () => {
		it("chunks page-to-host messages and reassembles host-to-page frames", () => {
			const nativeMessageListeners: Array<(event: { data: string }) => void> = [];
			const nativePostMessage = vi.fn();
			const addEventListener = vi.fn((_type: string, handler: (event: { data: string }) => void) => {
				nativeMessageListeners.push(handler);
			});
			getTestWindow().chrome = {
				webview: {
					postMessage: nativePostMessage,
					addEventListener,
				},
			} as unknown as Window["chrome"];

			installNativeInteropBridge(setup);
			const host = requireValue(window.infiniframe.host);
			const outboundEnvelope = {
				id: "upload",
				command: "Post" as const,
				version: 2,
				data: "🙂".repeat(300_000),
			};

			host.postData(outboundEnvelope);

			const sentFrames = nativePostMessage.mock.calls.map(([frame]) => frame as string);
			expect(sentFrames.length).toBeGreaterThan(1);
			expect(sentFrames.every((frame) => frame.startsWith("__infiniframe:chunk:v1:"))).toBe(true);

			const outboundReassembler = new MessageChunkReassembler();
			let receivedByHost: string | undefined;
			for (const frame of sentFrames) {
				const result = outboundReassembler.accept(frame);
				if (result.kind === "complete") receivedByHost = result.message;
			}
			expect(JSON.parse(receivedByHost ?? "null")).toEqual(outboundEnvelope);

			const receivedByPage: string[] = [];
			host.receiveCallback((message) => receivedByPage.push(message));
			const inboundMessage = JSON.stringify({
				id: "download",
				command: "Post",
				version: 2,
				data: "é".repeat(300_000),
			});
			const receiveNativeMessageHandler = nativeMessageListeners[0];
			if (!receiveNativeMessageHandler) throw new Error("Native message listener was not attached.");
			for (const frame of createMessageChunks(inboundMessage).reverse())
				receiveNativeMessageHandler({ data: frame });

			expect(receivedByPage).toEqual([inboundMessage]);
		});

		it("rejects outgoing envelopes synchronously above the negotiated limit", () => {
			setInteropMessageMaxSizeBytes(InteropMessageMinSizeBytes);
			getTestWindow().chrome = {
				webview: { postMessage: vi.fn(), addEventListener: vi.fn() },
			} as unknown as Window["chrome"];
			installNativeInteropBridge(setup);

			expect(() => requireValue(window.infiniframe.host).postData({
				id: "too-large",
				command: "Post",
				version: 2,
				data: "x".repeat(InteropMessageMinSizeBytes),
			})).toThrow(RangeError);
		});

		it("logs and surfaces native transport rejections", () => {
			const rejection = new Error("native transport rejected the message");
			const postMessage = vi.fn(() => {
				throw rejection;
			});
			getTestWindow().chrome = {
				webview: { postMessage, addEventListener: vi.fn() },
			} as unknown as Window["chrome"];
			installNativeInteropBridge(setup);
			const errorLogger = vi.spyOn(console, "error").mockImplementation(() => undefined);

			expect(() => requireValue(window.infiniframe.host).postData({
				id: "native-rejection",
				command: "Post",
				version: 2,
				data: "payload",
			})).toThrow(rejection);
			expect(errorLogger).toHaveBeenCalledWith(
				"[InfiniFrame] Native WebView rejected a web-message frame.",
				expect.objectContaining({ error: rejection }),
			);
		});
	});
});

function createSetup(): InfiniFrameSetup {
	return {
		nativeInteropBridgeInitialized: false,
		windowExternalBridgeInitialized: false,
		blazorModulesFetchPatchInitialized: false,
		blazorCustomElementsPatchInitialized: false,
		customElementsInitialized: false,
	};
}
