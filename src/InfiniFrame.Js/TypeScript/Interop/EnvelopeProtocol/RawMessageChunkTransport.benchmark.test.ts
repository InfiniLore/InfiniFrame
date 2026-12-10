import { it } from "vitest";
import {
	createMessageChunks,
	MessageChunkReassembler,
} from "./MessageChunkTransport";
import {
	createRawMessageChunks,
	RawMessageChunkReassembler,
} from "./RawMessageChunkTransport";

const payloadSizes = [64 * 1024, 1024 * 1024, 8 * 1024 * 1024];
const encoder = new TextEncoder();
const benchmarkIterations = 3;

for (const payloadSize of payloadSizes) {
	const payload = `ck:http\n${JSON.stringify({
		method: "POST",
		path: "/api/data",
		body: "x".repeat(payloadSize),
	})}`;
	const legacyEnvelope = JSON.stringify({
		id: "benchmark",
		command: "Post",
		version: 2,
		data: payload,
	});

	it(`benchmarks legacy and raw framing near ${payloadSize} payload bytes`, () => {
		const legacyFrames = createMessageChunks(legacyEnvelope);
		const rawFrames = createRawMessageChunks(payload);
		const legacyWireBytes = legacyFrames.reduce(
			(total, frame) => total + encoder.encode(frame).length,
			0,
		);
		const rawWireBytes = rawFrames.reduce(
			(total, frame) => total + encoder.encode(frame).length,
			0,
		);
		const legacyMilliseconds = measure(() => {
			const frames = createMessageChunks(legacyEnvelope);
			const reassembler = new MessageChunkReassembler();
			let complete: string | undefined;
			for (const frame of frames) {
				const result = reassembler.accept(frame);
				if (result.kind === "rejected") throw new Error(result.reason);
				if (result.kind === "complete") complete = result.message;
			}
			if (complete !== legacyEnvelope) throw new Error("Legacy reassembly mismatch.");
		});
		const rawMilliseconds = measure(() => {
			const frames = createRawMessageChunks(payload);
			const reassembler = new RawMessageChunkReassembler();
			let complete: string | undefined;
			for (const frame of frames) {
				const result = reassembler.accept(frame);
				if (result.kind === "rejected") throw new Error(result.reason);
				if (result.kind === "complete") complete = result.message;
			}
			if (complete !== payload) throw new Error("Raw reassembly mismatch.");
		});

		if (rawWireBytes >= legacyWireBytes)
			throw new Error("Raw framing unexpectedly produced a larger wire payload.");

		console.log(JSON.stringify({
			benchmark: "raw-message-framing-page-js",
			payloadUtf8Bytes: encoder.encode(payload).length,
			iterations: benchmarkIterations,
			legacy: {
				frameCount: legacyFrames.length,
				wireBytes: legacyWireBytes,
				createAndReassembleMs: legacyMilliseconds,
			},
			raw: {
				frameCount: rawFrames.length,
				wireBytes: rawWireBytes,
				createAndReassembleMs: rawMilliseconds,
			},
		}));
	});
}

function measure(action: () => void): number {
	action(); // Warm up JIT and caches before collecting timings.
	const started = performance.now();
	for (let iteration = 0; iteration < benchmarkIterations; iteration++) action();
	return (performance.now() - started) / benchmarkIterations;
}
