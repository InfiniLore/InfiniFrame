import {
	getInteropMessageMaxSizeBytes,
	InteropMessageHardMaxSizeBytes,
} from "./InteropEnvelopeProtocol";

export const BinaryMessageChunkPrefix = "__infiniframe:bytes:v1:";
const ChunkBytes = 48 * 1024;
const MaximumFrameBytes = 96 * 1024;
const MaximumConcurrentTransfers = 4;
const TransferLifetimeMilliseconds = 30_000;

interface Header {
	transferId: string;
	index: number;
	totalChunks: number;
	totalBytes: number;
	offset: number;
}

interface Assembly {
	totalChunks: number;
	totalBytes: number;
	chunks: Map<number, { offset: number; bytes: Uint8Array }>;
	receivedBytes: number;
	lastUpdated: number;
}

export type BinaryMessageChunkResult =
	| { kind: "notChunk" }
	| { kind: "pending" }
	| { kind: "complete"; bytes: Uint8Array }
	| { kind: "rejected"; reason: string };

/** Frames bytes in a versioned base64 fallback for native adapters that expose string messaging only. */
export function createBinaryMessageChunks(
	input: ArrayBuffer | ArrayBufferView,
): string[] {
	const bytes = copyBytes(input);
	const maximumBytes = getInteropMessageMaxSizeBytes();
	if (bytes.length > maximumBytes)
		throw new RangeError(
			`Binary web message exceeds the configured ${maximumBytes}-byte per-window limit.`,
		);

	const totalChunks = Math.max(1, Math.ceil(bytes.length / ChunkBytes));
	const transferId = createTransferId();
	return Array.from({ length: totalChunks }, (_, index) => {
		const offset = index * ChunkBytes;
		const chunk = bytes.subarray(
			offset,
			Math.min(offset + ChunkBytes, bytes.length),
		);
		const header: Header = {
			transferId,
			index,
			totalChunks,
			totalBytes: bytes.length,
			offset,
		};
		const frame = `${BinaryMessageChunkPrefix}${JSON.stringify(header)}\n${toBase64(chunk)}`;
		if (new TextEncoder().encode(frame).length > MaximumFrameBytes)
			throw new RangeError(
				"Binary chunk frame exceeds the native transport frame limit.",
			);
		return frame;
	});
}

/** Reassembles byte-indexed frames and rejects malformed or resource-exhausting transfers. */
export class BinaryMessageChunkReassembler {
	private readonly assemblies = new Map<string, Assembly>();
	private reservedBytes = 0;

	public clear(): void {
		this.assemblies.clear();
		this.reservedBytes = 0;
	}

	public accept(message: string): BinaryMessageChunkResult {
		if (!message.startsWith(BinaryMessageChunkPrefix))
			return { kind: "notChunk" };
		this.removeExpired();
		if (new TextEncoder().encode(message).length > MaximumFrameBytes)
			return {
				kind: "rejected",
				reason: "Binary chunk frame exceeds the native transport frame limit.",
			};

		const separator = message.indexOf("\n", BinaryMessageChunkPrefix.length);
		if (separator < 0)
			return {
				kind: "rejected",
				reason: "Binary chunk frame is missing its payload separator.",
			};

		let header: Header | undefined;
		let bytes: Uint8Array;
		try {
			header = JSON.parse(
				message.slice(BinaryMessageChunkPrefix.length, separator),
			) as Header;
			const encodedData = message.slice(separator + 1);
			bytes = fromBase64(encodedData);
			if (toBase64(bytes) !== encodedData)
				return this.rejectTransfer(
					header?.transferId,
					"Binary chunk base64 payload is not canonical.",
				);
		} catch {
			return this.rejectTransfer(
				header?.transferId,
				"Binary chunk header or base64 payload is malformed.",
			);
		}

		if (
			!header
			|| typeof header.transferId !== "string"
			|| !/^[0-9a-f]{32}$/i.test(header.transferId)
			|| !Number.isInteger(header.index)
			|| !Number.isInteger(header.totalChunks)
			|| !Number.isInteger(header.totalBytes)
			|| !Number.isInteger(header.offset)
			|| header.totalChunks <= 0
			|| header.index < 0
			|| header.index >= header.totalChunks
			|| header.totalBytes < 0
			|| header.totalBytes > getInteropMessageMaxSizeBytes()
			|| header.totalBytes > InteropMessageHardMaxSizeBytes
			|| header.offset < 0
			|| bytes.length > ChunkBytes
			|| header.offset + bytes.length > header.totalBytes
		)
			return this.rejectTransfer(
				header?.transferId,
				"Binary chunk metadata is invalid or exceeds the configured limit.",
			);

		if (header.totalChunks === 1) {
			if (
				header.index !== 0
				|| header.offset !== 0
				|| bytes.length !== header.totalBytes
			)
				return this.rejectTransfer(
					header.transferId,
					"Binary chunk payload does not match its declared size.",
				);
			return { kind: "complete", bytes };
		}
		if (
			header.totalBytes === 0
			|| header.totalChunks !== Math.ceil(header.totalBytes / ChunkBytes)
			|| header.offset !== header.index * ChunkBytes
			|| bytes.length
				!== Math.min(ChunkBytes, header.totalBytes - header.offset)
		)
			return this.rejectTransfer(
				header.transferId,
				"Binary chunk count, offset, or length is invalid.",
			);

		let assembly = this.assemblies.get(header.transferId);
		if (!assembly) {
			const aggregateLimit = Math.min(
				InteropMessageHardMaxSizeBytes,
				getInteropMessageMaxSizeBytes() * 2,
			);
			if (
				this.assemblies.size >= MaximumConcurrentTransfers
				|| this.reservedBytes + header.totalBytes > aggregateLimit
			)
				return {
					kind: "rejected",
					reason: "Too many binary web-message transfers are active.",
				};
			assembly = {
				totalChunks: header.totalChunks,
				totalBytes: header.totalBytes,
				chunks: new Map(),
				receivedBytes: 0,
				lastUpdated: Date.now(),
			};
			this.assemblies.set(header.transferId, assembly);
			this.reservedBytes += header.totalBytes;
		}
		if (
			assembly.totalChunks !== header.totalChunks
			|| assembly.totalBytes !== header.totalBytes
		) {
			this.remove(header.transferId);
			return {
				kind: "rejected",
				reason: "Binary chunk metadata changed during reassembly.",
			};
		}
		const previous = assembly.chunks.get(header.index);
		if (previous) {
			if (
				previous.offset !== header.offset
				|| !equalBytes(previous.bytes, bytes)
			) {
				this.remove(header.transferId);
				return {
					kind: "rejected",
					reason: "Conflicting duplicate binary chunk.",
				};
			}
			return { kind: "pending" };
		}

		assembly.chunks.set(header.index, { offset: header.offset, bytes });
		assembly.receivedBytes += bytes.length;
		assembly.lastUpdated = Date.now();
		if (assembly.chunks.size !== assembly.totalChunks)
			return { kind: "pending" };
		if (assembly.receivedBytes !== assembly.totalBytes) {
			this.remove(header.transferId);
			return {
				kind: "rejected",
				reason:
					"Reassembled binary message size does not match its declaration.",
			};
		}
		const result = new Uint8Array(assembly.totalBytes);
		let expectedOffset = 0;
		for (let index = 0; index < assembly.totalChunks; index++) {
			const chunk = assembly.chunks.get(index);
			if (!chunk || chunk.offset !== expectedOffset) {
				this.remove(header.transferId);
				return {
					kind: "rejected",
					reason: "Binary message contains missing or out-of-order chunks.",
				};
			}
			result.set(chunk.bytes, expectedOffset);
			expectedOffset += chunk.bytes.length;
		}
		this.remove(header.transferId);
		return { kind: "complete", bytes: result };
	}

	private removeExpired(): void {
		const cutoff = Date.now() - TransferLifetimeMilliseconds;
		for (const [id, assembly] of this.assemblies)
			if (assembly.lastUpdated < cutoff) this.remove(id);
	}

	private remove(id: string): void {
		const assembly = this.assemblies.get(id);
		if (!assembly) return;
		this.assemblies.delete(id);
		this.reservedBytes -= assembly.totalBytes;
	}

	private rejectTransfer(
		transferId: string | undefined,
		reason: string,
	): BinaryMessageChunkResult {
		if (transferId && /^[0-9a-f]{32}$/i.test(transferId))
			this.remove(transferId);
		return { kind: "rejected", reason };
	}
}

function copyBytes(input: ArrayBuffer | ArrayBufferView): Uint8Array {
	if (input instanceof ArrayBuffer) return new Uint8Array(input.slice(0));
	if (ArrayBuffer.isView(input))
		return new Uint8Array(
			input.buffer,
			input.byteOffset,
			input.byteLength,
		).slice();
	throw new TypeError(
		"Binary web message must be an ArrayBuffer or ArrayBufferView.",
	);
}

function toBase64(bytes: Uint8Array): string {
	let binary = "";
	for (let offset = 0; offset < bytes.length; offset += 0x8000)
		binary += String.fromCharCode(
			...bytes.subarray(offset, Math.min(offset + 0x8000, bytes.length)),
		);
	return btoa(binary);
}

function fromBase64(value: string): Uint8Array {
	const binary = atob(value);
	const bytes = new Uint8Array(binary.length);
	for (let index = 0; index < binary.length; index++)
		bytes[index] = binary.charCodeAt(index);
	return bytes;
}

function createTransferId(): string {
	const bytes = new Uint8Array(16);
	globalThis.crypto.getRandomValues(bytes);
	return Array.from(bytes, (byte) => byte.toString(16).padStart(2, "0")).join(
		"",
	);
}

function equalBytes(left: Uint8Array, right: Uint8Array): boolean {
	return (
		left.length === right.length
		&& left.every((value, index) => value === right[index])
	);
}
