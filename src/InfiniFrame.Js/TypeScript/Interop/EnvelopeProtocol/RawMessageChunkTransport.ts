import {
	getInteropMessageMaxSizeBytes,
	InteropMessageChunkDataSizeBytes,
	InteropMessageHardMaxSizeBytes,
} from "./InteropEnvelopeProtocol";

export const RawMessageChunkPrefix = "__infiniframe:raw-chunk:v1:";
const MaximumChunkFrameSizeBytes = 96 * 1024;
const MaximumConcurrentTransfers = 4;
const TransferLifetimeMilliseconds = 30_000;

interface RawMessageChunkHeader {
	transferId: string;
	index: number;
	totalChunks: number;
	totalBytes: number;
	offset: number;
}

interface RawMessageAssembly {
	totalChunks: number;
	totalBytes: number;
	chunks: Map<number, { offset: number; bytes: Uint8Array }>;
	receivedBytes: number;
	lastUpdated: number;
}

export type RawMessageChunkResult =
	| { kind: "notChunk" }
	| { kind: "pending" }
	| { kind: "complete"; message: string }
	| { kind: "rejected"; reason: string };

/** Frames raw UTF-8 text without JSON-escaping or base64-encoding its payload. */
export function createRawMessageChunks(message: string): string[] {
	const bytes = new TextEncoder().encode(message);
	const maximumBytes = getInteropMessageMaxSizeBytes();
	if (bytes.length > maximumBytes) {
		throw new RangeError(
			`Raw web message exceeds the configured ${maximumBytes}-byte per-window limit.`,
		);
	}

	const chunks = createUtf8Chunks(bytes);
	const transferId = createTransferId();
	return chunks.map(({ offset, bytes: chunk }, index) => {
		const header: RawMessageChunkHeader = {
			transferId,
			index,
			totalChunks: chunks.length,
			totalBytes: bytes.length,
			offset,
		};
		return `${RawMessageChunkPrefix}${JSON.stringify(header)}\n${new TextDecoder("utf-8", { fatal: true }).decode(chunk)}`;
	});
}

/** Reassembles raw UTF-8 frames before delivering their text to raw subscribers. */
export class RawMessageChunkReassembler {
	private readonly assemblies = new Map<string, RawMessageAssembly>();
	private reservedBytes = 0;

	public clear(): void {
		this.assemblies.clear();
		this.reservedBytes = 0;
	}

	public accept(message: string): RawMessageChunkResult {
		if (!message.startsWith(RawMessageChunkPrefix)) return { kind: "notChunk" };
		this.removeExpired();

		if (new TextEncoder().encode(message).length > MaximumChunkFrameSizeBytes)
			return { kind: "rejected", reason: "Raw chunk frame exceeds the native transport frame limit." };

		const separator = message.indexOf("\n", RawMessageChunkPrefix.length);
		if (separator < 0)
			return { kind: "rejected", reason: "Raw chunk frame is missing its payload separator." };

		let header: RawMessageChunkHeader;
		try {
			header = JSON.parse(message.slice(RawMessageChunkPrefix.length, separator)) as RawMessageChunkHeader;
		} catch {
			return { kind: "rejected", reason: "Raw chunk header JSON is malformed." };
		}

		if (
			!header
			|| typeof header.transferId !== "string"
			|| !/^[0-9a-f]{32}$/i.test(header.transferId)
			|| !Number.isInteger(header.index)
			|| !Number.isInteger(header.totalChunks)
			|| !Number.isInteger(header.totalBytes)
			|| !Number.isInteger(header.offset)
			|| header.totalBytes < 0
			|| header.totalBytes > getInteropMessageMaxSizeBytes()
			|| header.totalBytes > InteropMessageHardMaxSizeBytes
			|| header.totalChunks <= 0
			|| header.index < 0
			|| header.index >= header.totalChunks
			|| header.offset < 0
			|| (header.totalBytes === 0 && (header.index !== 0 || header.totalChunks !== 1 || header.offset !== 0))
			|| (header.totalChunks > 1
				&& (header.totalBytes === 0
					|| header.totalChunks > Math.floor(header.totalBytes / (InteropMessageChunkDataSizeBytes - 3)) + 2))
		) {
			return { kind: "rejected", reason: "Raw chunk metadata is invalid or exceeds the configured message limit." };
		}

		const data = new TextEncoder().encode(message.slice(separator + 1));
		if (data.length > InteropMessageChunkDataSizeBytes
			|| header.offset + data.length > header.totalBytes
			|| (header.totalBytes > 0 && data.length === 0))
			return { kind: "rejected", reason: "Raw chunk offset or payload size is invalid." };

		if (header.totalChunks === 1) {
			if (header.index !== 0 || header.offset !== 0 || data.length !== header.totalBytes)
				return { kind: "rejected", reason: "Raw chunk payload does not match its declared size." };
			return this.decode(data);
		}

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
				return { kind: "rejected", reason: "Too many raw web-message transfers are active." };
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

		if (assembly.totalChunks !== header.totalChunks || assembly.totalBytes !== header.totalBytes) {
			this.removeAssembly(header.transferId);
			return { kind: "rejected", reason: "Raw chunk metadata changed during reassembly." };
		}

		const previous = assembly.chunks.get(header.index);
		if (previous) {
			if (previous.offset !== header.offset || !bytesEqual(previous.bytes, data)) {
				this.removeAssembly(header.transferId);
				return { kind: "rejected", reason: "Conflicting duplicate raw web-message chunk." };
			}
			return { kind: "pending" };
		}

		assembly.chunks.set(header.index, { offset: header.offset, bytes: data });
		assembly.receivedBytes += data.length;
		assembly.lastUpdated = Date.now();
		if (assembly.receivedBytes > assembly.totalBytes) {
			this.removeAssembly(header.transferId);
			return { kind: "rejected", reason: "Reassembled raw message exceeded its declared size." };
		}
		if (assembly.chunks.size !== assembly.totalChunks) return { kind: "pending" };

		if (assembly.receivedBytes !== assembly.totalBytes) {
			this.removeAssembly(header.transferId);
			return { kind: "rejected", reason: "Reassembled raw message did not match its declared size." };
		}

		const complete = new Uint8Array(assembly.totalBytes);
		let expectedOffset = 0;
		for (let index = 0; index < assembly.totalChunks; index++) {
			const chunk = assembly.chunks.get(index);
			if (!chunk || chunk.offset !== expectedOffset) {
				this.removeAssembly(header.transferId);
				return { kind: "rejected", reason: "Raw message chunks are missing or out of sequence." };
			}
			complete.set(chunk.bytes, expectedOffset);
			expectedOffset += chunk.bytes.length;
		}
		this.removeAssembly(header.transferId);
		return this.decode(complete);
	}

	private decode(bytes: Uint8Array): RawMessageChunkResult {
		try {
			return { kind: "complete", message: new TextDecoder("utf-8", { fatal: true }).decode(bytes) };
		} catch {
			return { kind: "rejected", reason: "Reassembled raw web message is not valid UTF-8." };
		}
	}

	private removeExpired(): void {
		const cutoff = Date.now() - TransferLifetimeMilliseconds;
		for (const [transferId, assembly] of this.assemblies) {
			if (assembly.lastUpdated < cutoff) this.removeAssembly(transferId);
		}
	}

	private removeAssembly(transferId: string): void {
		const assembly = this.assemblies.get(transferId);
		if (!assembly) return;
		this.assemblies.delete(transferId);
		this.reservedBytes -= assembly.totalBytes;
	}
}

function createUtf8Chunks(bytes: Uint8Array): Array<{ offset: number; bytes: Uint8Array }> {
	if (bytes.length === 0) return [{ offset: 0, bytes }];

	const chunks: Array<{ offset: number; bytes: Uint8Array }> = [];
	let offset = 0;
	while (offset < bytes.length) {
		let end = Math.min(offset + InteropMessageChunkDataSizeBytes, bytes.length);
		while (end < bytes.length && (bytes[end] & 0xc0) === 0x80) end--;
		if (end === offset) throw new RangeError("Could not split raw message at a UTF-8 character boundary.");
		chunks.push({ offset, bytes: bytes.subarray(offset, end) });
		offset = end;
	}
	return chunks;
}

function createTransferId(): string {
	const cryptoApi = globalThis.crypto as Crypto & { randomUUID?: () => string };
	if (typeof cryptoApi.randomUUID === "function")
		return cryptoApi.randomUUID().replace(/-/g, "");
	const bytes = new Uint8Array(16);
	cryptoApi.getRandomValues(bytes);
	return Array.from(bytes, (byte) => byte.toString(16).padStart(2, "0")).join("");
}

function bytesEqual(left: Uint8Array, right: Uint8Array): boolean {
	if (left.length !== right.length) return false;
	return left.every((value, index) => value === right[index]);
}
