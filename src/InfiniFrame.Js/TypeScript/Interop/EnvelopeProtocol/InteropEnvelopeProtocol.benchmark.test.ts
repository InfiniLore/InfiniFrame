import { it } from "vitest";
import { parseIncomingMessage } from "./InteropEnvelopeProtocol";

const payloadSizes = [1024 * 1024, 8 * 1024 * 1024];
const benchmarkIterations = 5;
const encoder = new TextEncoder();
const NonEnvelopeError = "Envelope root must be a JSON object.";

for (const payloadSize of payloadSizes) {
	const message = `ck:http\n${"x".repeat(payloadSize)}`;
	const utf8Bytes = encoder.encode(message).length;

	it(`benchmarks non-envelope routing near ${payloadSize} UTF-8 bytes`, () => {
		let currentResult = "";
		let legacyResult = "";
		const currentMilliseconds = measure(() => {
			currentResult = readParseError(parseIncomingMessage(message));
		});
		const legacyMilliseconds = measure(() => {
			// Reproduce the previous router's eager size check before candidate detection.
			// TextEncoder allocates one byte array of this size for every raw message.
			encoder.encode(message);
			legacyResult = readParseError(parseIncomingMessage(message));
		});

		if (currentResult !== NonEnvelopeError || legacyResult !== currentResult)
			throw new Error("Non-envelope routing changed its result.");

		console.log(JSON.stringify({
			benchmark: "non-envelope-envelope-router",
			messageUtf8Bytes: utf8Bytes,
			iterations: benchmarkIterations,
			legacyEagerEncoding: {
				encodedBytesAllocatedPerMessage: utf8Bytes,
				averageMsPerMessage: legacyMilliseconds,
			},
			candidateAware: {
				encodedBytesAllocatedPerMessage: 0,
				averageMsPerMessage: currentMilliseconds,
			},
		}));
	});
}

function readParseError(result: ReturnType<typeof parseIncomingMessage>): string {
	return "error" in result ? result.error : "parsed";
}

function measure(action: () => void): number {
	action(); // Warm up JIT and caches before collecting timings.
	const started = performance.now();
	for (let iteration = 0; iteration < benchmarkIterations; iteration++) action();
	return (performance.now() - started) / benchmarkIterations;
}
