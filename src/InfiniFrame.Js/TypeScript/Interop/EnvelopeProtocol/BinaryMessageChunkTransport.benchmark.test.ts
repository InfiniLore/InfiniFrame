import { describe, it } from "vitest";
import {
	BinaryMessageChunkReassembler,
	type BinaryMessageChunkResult,
	createBinaryMessageChunks,
} from "./BinaryMessageChunkTransport";
import {
	createRawMessageChunks,
	RawMessageChunkReassembler,
} from "./RawMessageChunkTransport";

describe("binary messaging benchmark", () => {
	it("reports fallback size and local framing/reassembly costs", () => {
		for (const size of [64 * 1024, 1024 * 1024, 8 * 1024 * 1024]) {
			const bytes = Uint8Array.from(
				{ length: size },
				(_, index) => index & 0xff,
			);
			const base64Text = toBase64(bytes);
			const byteStart = performance.now();
			const binaryFrames = createBinaryMessageChunks(bytes);
			const binaryCarrierFrames = binaryFrames.flatMap((frame) =>
				createRawMessageChunks(frame),
			);
			const byteCreateMs = performance.now() - byteStart;
			const byteReceiver = new BinaryMessageChunkReassembler();
			const byteCarrierReceiver = new RawMessageChunkReassembler();
			const byteReceiveStart = performance.now();
			let binaryResult: BinaryMessageChunkResult = { kind: "notChunk" };
			for (const frame of binaryCarrierFrames) {
				const carrierResult = byteCarrierReceiver.accept(frame);
				if (carrierResult.kind === "complete")
					binaryResult = byteReceiver.accept(carrierResult.message);
			}
			const byteReceiveMs = performance.now() - byteReceiveStart;

			const textStart = performance.now();
			const textFrames = createRawMessageChunks(base64Text);
			const textCreateMs = performance.now() - textStart;
			const textReceiver = new RawMessageChunkReassembler();
			const textReceiveStart = performance.now();
			let textResult = textReceiver.accept(textFrames[0]);
			for (const frame of textFrames.slice(1))
				textResult = textReceiver.accept(frame);
			const textReceiveMs = performance.now() - textReceiveStart;

			if (
				binaryResult?.kind !== "complete"
				|| binaryResult.bytes.length !== size
				|| !binaryResult.bytes.every((byte, index) => byte === bytes[index])
				|| textResult?.kind !== "complete"
				|| textResult.message !== base64Text
			)
				throw new Error("Benchmark framing did not reassemble its payload.");

			console.log(
				`Byte transport benchmark, payload=${size} bytes: `
					+ `binary carrier frames=${binaryCarrierFrames.length}, wire=${wireBytes(binaryCarrierFrames)} bytes, `
					+ `create=${byteCreateMs.toFixed(2)} ms, receive=${byteReceiveMs.toFixed(2)} ms, `
					+ `throughput=${throughput(size, byteCreateMs + byteReceiveMs).toFixed(2)} MiB/s, `
					+ `estimated full-payload buffers=3; `
					+ `base64 raw-text frames=${textFrames.length}, wire=${wireBytes(textFrames)} bytes, `
					+ `create=${textCreateMs.toFixed(2)} ms, receive=${textReceiveMs.toFixed(2)} ms, `
					+ `throughput=${throughput(size, textCreateMs + textReceiveMs).toFixed(2)} MiB/s, `
					+ `estimated full-payload buffers=3; active assembly bound=4 transfers, `
					+ `32 MiB reserved at the default 16 MiB per-window limit.`,
			);
		}
	});
});

function toBase64(bytes: Uint8Array): string {
	let binary = "";
	for (let offset = 0; offset < bytes.length; offset += 0x8000)
		binary += String.fromCharCode(
			...bytes.subarray(offset, Math.min(offset + 0x8000, bytes.length)),
		);
	return btoa(binary);
}

function wireBytes(frames: string[]): number {
	return frames.reduce(
		(total, frame) => total + new TextEncoder().encode(frame).length,
		0,
	);
}

function throughput(payloadBytes: number, elapsedMilliseconds: number): number {
	return payloadBytes / (1024 * 1024) / (elapsedMilliseconds / 1000);
}
