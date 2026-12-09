// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
import { afterEach, describe, expect, it, vi } from "vitest";
import {
	createEnvelopeMessage,
	InteropMessageMaxSizeBytes,
	InteropMessageMinSizeBytes,
	parseIncomingMessage,
	setInteropMessageMaxSizeBytes,
} from "./InteropEnvelopeProtocol";
import vectors from "./interop-envelope-golden-vectors.json";

// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
type CreateVector = {
	name: string;
	id: string;
	data: string | null;
	expectedMessage: string;
};

type ParseVector = {
	name: string;
	message: string;
	success: boolean;
	messageId?: string;
	payload?: string | null;
	errorContains?: string;
};

type GoldenVectors = {
	createVectors: CreateVector[];
	parseVectors: ParseVector[];
};

function loadGoldenVectors(): GoldenVectors {
	return vectors as GoldenVectors;
}

describe("InteropEnvelopeProtocol", () => {
	const vectors = loadGoldenVectors();
	afterEach(() => setInteropMessageMaxSizeBytes(InteropMessageMaxSizeBytes));

	it("createEnvelopeMessage follows golden vectors", () => {
		for (const vector of vectors.createVectors) {
			const actual = createEnvelopeMessage(vector.id, vector.data);
			expect(actual, vector.name).toBe(vector.expectedMessage);
		}
	});

	it("parseIncomingMessage follows golden vectors", () => {
		for (const vector of vectors.parseVectors) {
			const result = parseIncomingMessage(vector.message);
			if ("error" in result) {
				expect(vector.success, vector.name).toBe(false);
				expect(
					result.error.includes(vector.errorContains ?? ""),
					vector.name,
				).toBe(true);
				continue;
			}

			expect(vector.success, vector.name).toBe(true);
			expect(result.messageId, vector.name).toBe(vector.messageId);
			expect(result.payload ?? null, vector.name).toBe(vector.payload ?? null);
		}
	});

	it("rejects oversize messages", () => {
		const message = `{"id":"test","command":"Post","version":2,"data":"${"a".repeat(InteropMessageMaxSizeBytes)}"}`;
		const result = parseIncomingMessage(message);
		expect("error" in result).toBe(true);
		if ("error" in result) {
			expect(result.error).toContain("exceeds max size");
		}
	});

	it("ignores large non-envelope strings before UTF-8 encoding", () => {
		// Arrange
		const encode = vi.spyOn(TextEncoder.prototype, "encode");
		const message = `ck:http\n${"x".repeat(InteropMessageMaxSizeBytes)}`;

		// Act
		const result = parseIncomingMessage(message);

		// Assert
		expect(result).toEqual({ error: "Envelope root must be a JSON object." });
		expect(encode).not.toHaveBeenCalled();
		encode.mockRestore();
	});

	it("accepts exactly the configured limit and rejects one byte over including envelope overhead", () => {
		const limit = InteropMessageMinSizeBytes;
		setInteropMessageMaxSizeBytes(limit);
		const prefix = "{\"id\":\"test\",\"command\":\"Post\",\"version\":2,\"data\":\"";
		const suffix = "\"}";
		const overhead = new TextEncoder().encode(prefix + suffix).length;
		const exact = `${prefix}${"a".repeat(limit - overhead)}${suffix}`;
		const over = `${prefix}${"a".repeat(limit - overhead + 1)}${suffix}`;

		expect(new TextEncoder().encode(exact).length).toBe(limit);
		expect("error" in parseIncomingMessage(exact)).toBe(false);
		expect(new TextEncoder().encode(over).length).toBe(limit + 1);
		expect(parseIncomingMessage(over)).toEqual({
			error: `Message exceeds max size of ${limit} bytes.`,
		});
	});

	it("measures multibyte envelope payloads in UTF-8 bytes", () => {
		const limit = InteropMessageMinSizeBytes;
		setInteropMessageMaxSizeBytes(limit);
		const prefix = "{\"id\":\"test\",\"command\":\"Post\",\"version\":2,\"data\":\"";
		const suffix = "\"}";
		const payloadBytes = limit - new TextEncoder().encode(prefix + suffix).length;
		const payload = "é".repeat(Math.floor(payloadBytes / 2))
			+ (payloadBytes % 2 === 0 ? "" : "a");
		const envelope = `${prefix}${payload}${suffix}`;

		expect(new TextEncoder().encode(envelope).length).toBe(limit);
		expect("error" in parseIncomingMessage(envelope)).toBe(false);
	});
});
