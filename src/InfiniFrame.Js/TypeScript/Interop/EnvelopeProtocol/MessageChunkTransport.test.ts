import { afterEach, describe, expect, it } from "vitest";
import {
	InteropMessageMaxSizeBytes,
	InteropMessageMinSizeBytes,
	setInteropMessageMaxSizeBytes,
} from "./InteropEnvelopeProtocol";
import {
	createMessageChunks,
	MessageChunkReassembler,
} from "./MessageChunkTransport";

describe("MessageChunkTransport", () => {
	afterEach(() => setInteropMessageMaxSizeBytes(InteropMessageMaxSizeBytes));

	it("allows an outgoing message exactly at the configured per-window limit", () => {
		const limit = InteropMessageMinSizeBytes;
		setInteropMessageMaxSizeBytes(limit);
		const prefix = "{\"id\":\"upload\",\"command\":\"Post\",\"version\":2,\"data\":\"";
		const suffix = "\"}";
		const overhead = new TextEncoder().encode(prefix + suffix).length;
		const message = `${prefix}${"a".repeat(limit - overhead)}${suffix}`;
		const frames = createMessageChunks(message);
		const reassembler = new MessageChunkReassembler();
		let reassembled: string | undefined;

		for (const frame of frames) {
			const result = reassembler.accept(frame);
			if (result.kind === "complete") reassembled = result.message;
			else expect(result.kind).not.toBe("rejected");
		}

		expect(new TextEncoder().encode(message).length).toBe(limit);
		expect(frames.length).toBeGreaterThan(1);
		expect(reassembled).toBe(message);
	});

	it("chunks and reassembles large UTF-8 messages without changing their bytes", () => {
		const message = `{"id":"upload","command":"Post","version":2,"data":"${"🙂".repeat(300_000)}"}`;
		const frames = createMessageChunks(message);
		const reassembler = new MessageChunkReassembler();
		let reassembled: string | undefined;

		for (const frame of [...frames].reverse()) {
			expect(new TextEncoder().encode(frame).length).toBeLessThanOrEqual(96 * 1024);
			const result = reassembler.accept(frame);
			if (result.kind === "complete") reassembled = result.message;
			else expect(result.kind).not.toBe("rejected");
		}

		expect(frames.length).toBeGreaterThan(1);
		expect(reassembled).toBe(message);
	});

	it("rejects outgoing messages one byte over the configured limit", () => {
		setInteropMessageMaxSizeBytes(InteropMessageMinSizeBytes);
		const message = `{"id":"upload","command":"Post","version":2,"data":"${"a".repeat(InteropMessageMinSizeBytes)}"}`;

		expect(() => createMessageChunks(message)).toThrow(RangeError);
	});

	it("rejects a reassembled transfer that exceeds the configured per-window limit", () => {
		const message = `{"id":"upload","command":"Post","version":2,"data":"${"a".repeat(InteropMessageMinSizeBytes)}"}`;
		const frames = createMessageChunks(message);
		setInteropMessageMaxSizeBytes(InteropMessageMinSizeBytes);
		const result = new MessageChunkReassembler().accept(frames[0]!);

		expect(result.kind).toBe("rejected");
		if (result.kind === "rejected") expect(result.reason).toContain("configured");
	});

	it("rejects frames that exceed the native transport frame limit", () => {
		const result = new MessageChunkReassembler().accept(
			"__infiniframe:chunk:v1:" + "x".repeat(96 * 1024),
		);

		expect(result.kind).toBe("rejected");
		if (result.kind === "rejected") expect(result.reason).toContain("native transport frame limit");
	});
});
