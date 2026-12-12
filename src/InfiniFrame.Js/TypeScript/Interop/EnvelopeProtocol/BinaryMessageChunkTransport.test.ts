import { beforeEach, describe, expect, it } from "vitest";
import {
	BinaryMessageChunkPrefix,
	BinaryMessageChunkReassembler,
	createBinaryMessageChunks,
} from "./BinaryMessageChunkTransport";

describe("BinaryMessageChunkTransport", () => {
	let receiver: BinaryMessageChunkReassembler;

	beforeEach(() => {
		receiver = new BinaryMessageChunkReassembler();
	});

	it("round trips empty payloads and every byte value", () => {
		for (const source of [
			new Uint8Array(),
			Uint8Array.from({ length: 256 }, (_, i) => i),
		]) {
			const frames = createBinaryMessageChunks(source);
			const result = receiver.accept(frames[0]);
			expect(result.kind).toBe("complete");
			if (result.kind === "complete") expect(result.bytes).toEqual(source);
		}
	});

	it("copies ArrayBufferView ranges and preserves invalid UTF-8 bytes", () => {
		const source = new Uint8Array([0x41, 0x00, 0xff, 0xc3, 0x28, 0x42]);
		const frames = createBinaryMessageChunks(new DataView(source.buffer, 1, 4));
		const result = receiver.accept(frames[0]);
		expect(result.kind).toBe("complete");
		if (result.kind === "complete")
			expect(result.bytes).toEqual(new Uint8Array([0x00, 0xff, 0xc3, 0x28]));
	});

	it("reassembles multi-frame payloads by byte offset in any arrival order", () => {
		const source = Uint8Array.from(
			{ length: 120_000 },
			(_, i) => (i * 37) & 0xff,
		);
		const frames = createBinaryMessageChunks(source);
		expect(frames.length).toBeGreaterThan(1);
		let result = receiver.accept(frames[1]);
		expect(result.kind).toBe("pending");
		result = receiver.accept(frames[0]);
		if (frames.length > 2) expect(result.kind).toBe("pending");
		for (const frame of frames.slice(2)) result = receiver.accept(frame);
		expect(result.kind).toBe("complete");
		if (result.kind === "complete") expect(result.bytes).toEqual(source);
	});

	it("rejects malformed, conflicting duplicate, and incomplete metadata", () => {
		expect(receiver.accept(`${BinaryMessageChunkPrefix}{"broken"`).kind).toBe(
			"rejected",
		);
		const [frame] = createBinaryMessageChunks(new Uint8Array(60_000));
		expect(receiver.accept(frame).kind).toBe("pending");
		expect(
			receiver.accept(frame.replace('"offset":0', '"offset":1')).kind,
		).toBe("rejected");
		receiver.clear();
		expect(receiver.accept(frame).kind).toBe("pending");
		const headerEnd = frame.indexOf("\n");
		const header = JSON.parse(
			frame.slice(BinaryMessageChunkPrefix.length, headerEnd),
		) as {
			transferId: string;
		};
		const conflict = frame.replace(/A+$/, "AQ==");
		expect(receiver.accept(conflict).kind).toBe("rejected");
		expect(header.transferId).toMatch(/^[0-9a-f]{32}$/);
	});

	it("bounds concurrent partial transfers", () => {
		const partialTransfers = Array.from({ length: 5 }, (_, transfer) =>
			createBinaryMessageChunks(new Uint8Array(48 * 1024 + 1).fill(transfer)),
		);
		for (let index = 0; index < 4; index++)
			expect(receiver.accept(partialTransfers[index][0]).kind).toBe("pending");
		expect(receiver.accept(partialTransfers[4][0])).toMatchObject({
			kind: "rejected",
			reason: "Too many binary web-message transfers are active.",
		});
	});
});
