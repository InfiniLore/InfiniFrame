import { afterEach, describe, expect, it } from "vitest";
import {
	getInteropMessageMaxSizeBytes,
	InteropMessageMinSizeBytes,
	setInteropMessageMaxSizeBytes,
} from "./InteropEnvelopeProtocol";
import {
	createRawMessageChunks,
	RawMessageChunkPrefix,
	RawMessageChunkReassembler,
} from "./RawMessageChunkTransport";

describe("RawMessageChunkTransport", () => {
	afterEach(() => setInteropMessageMaxSizeBytes(16 * 1024 * 1024));

	it("reassembles raw UTF-8 text without base64 payload encoding", () => {
		// Arrange
		const message = `ck:http\n{"method":"POST"}\n${"🙂é".repeat(40_000)}`;
		const frames = createRawMessageChunks(message);
		const reassembler = new RawMessageChunkReassembler();

		// Act
		const results = [...frames].reverse().map((frame) => reassembler.accept(frame));
		const completed = results.find((result) => result.kind === "complete");

		// Assert
		expect(frames.length).toBeGreaterThan(1);
		for (const frame of frames) {
			expect(frame.startsWith(RawMessageChunkPrefix)).toBe(true);
			const headerEnd = frame.indexOf("\n", RawMessageChunkPrefix.length);
			const header = JSON.parse(frame.slice(RawMessageChunkPrefix.length, headerEnd)) as Record<string, unknown>;
			expect(header).not.toHaveProperty("data");
			expect(new TextEncoder().encode(frame).length).toBeLessThan(96 * 1024);
		}
		expect(completed).toEqual({ kind: "complete", message });
	});

	it("frames an empty raw message as a complete single frame", () => {
		// Arrange
		const reassembler = new RawMessageChunkReassembler();

		// Act
		const frames = createRawMessageChunks("");
		const result = reassembler.accept(frames[0]!);

		// Assert
		expect(frames).toHaveLength(1);
		expect(result).toEqual({ kind: "complete", message: "" });
	});

	it("rejects raw text beyond the negotiated per-window limit", () => {
		// Arrange
		setInteropMessageMaxSizeBytes(InteropMessageMinSizeBytes);
		const overLimit = "x".repeat(getInteropMessageMaxSizeBytes() + 1);

		// Act & Assert
		expect(() => createRawMessageChunks(overLimit)).toThrow(RangeError);
	});

	it("rejects a raw frame whose encoded size exceeds the frame bound", () => {
		// Arrange
		const message = `prefix${"x".repeat(96 * 1024)}`;
		const frame = `${RawMessageChunkPrefix}${JSON.stringify({
			transferId: "0123456789abcdef0123456789abcdef",
			index: 0,
			totalChunks: 1,
			totalBytes: message.length,
			offset: 0,
		})}\n${message}`;
		const reassembler = new RawMessageChunkReassembler();

		// Act
		const result = reassembler.accept(frame);

		// Assert
		expect(result.kind).toBe("rejected");
		if (result.kind === "rejected")
			expect(result.reason).toContain("frame limit");
	});
});
