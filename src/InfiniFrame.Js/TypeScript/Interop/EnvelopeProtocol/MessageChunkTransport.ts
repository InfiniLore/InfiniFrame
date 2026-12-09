import {
	getInteropMessageMaxSizeBytes,
	InteropMessageChunkDataSizeBytes,
	InteropMessageHardMaxSizeBytes,
} from "./InteropEnvelopeProtocol";

export const MessageChunkPrefix = "__infiniframe:chunk:v1:";
const MaximumChunkFrameSizeBytes = 96 * 1024;
const MaximumConcurrentTransfers = 4;
const TransferLifetimeMilliseconds = 30_000;

interface MessageChunkFrame {
	transferId: string;
	index: number;
	totalChunks: number;
	totalBytes: number;
	data: string;
}

interface MessageAssembly {
	totalChunks: number;
	totalBytes: number;
	chunks: Map<number, Uint8Array>;
	receivedBytes: number;
	lastUpdated: number;
}

export type MessageChunkResult =
	| { kind: "notChunk" }
	| { kind: "pending" }
	| { kind: "complete"; message: string }
	| { kind: "rejected"; reason: string };

/** Splits a serialized message into transport-safe string frames when needed. */
export function createMessageChunks(message: string): string[] {
	const bytes = new TextEncoder().encode(message);
	if (bytes.length > getInteropMessageMaxSizeBytes()) {
		throw new RangeError(
			`Serialized web message exceeds the configured ${getInteropMessageMaxSizeBytes()}-byte per-window limit.`,
		);
	}

	if (bytes.length <= InteropMessageChunkDataSizeBytes) return [message];

	const transferId = createTransferId();
	const totalChunks = Math.ceil(bytes.length / InteropMessageChunkDataSizeBytes);
	const frames: string[] = [];
	for (let index = 0; index < totalChunks; index++) {
		const offset = index * InteropMessageChunkDataSizeBytes;
		const chunk = bytes.subarray(offset, Math.min(offset + InteropMessageChunkDataSizeBytes, bytes.length));
		const frame: MessageChunkFrame = {
			transferId,
			index,
			totalChunks,
			totalBytes: bytes.length,
			data: encodeBase64(chunk),
		};
		frames.push(MessageChunkPrefix + JSON.stringify(frame));
	}

	return frames;
}

/** Reassembles chunk frames received from the native host before normal message routing. */
export class MessageChunkReassembler {
	private readonly assemblies = new Map<string, MessageAssembly>();
	private reservedBytes = 0;

	public accept(message: string): MessageChunkResult {
		if (!message.startsWith(MessageChunkPrefix)) return { kind: "notChunk" };
		this.removeExpired();

		if (new TextEncoder().encode(message).length > MaximumChunkFrameSizeBytes)
			return { kind: "rejected", reason: "Chunk frame exceeds the native transport frame limit." };

		let frame: MessageChunkFrame;
		try {
			frame = JSON.parse(message.slice(MessageChunkPrefix.length)) as MessageChunkFrame;
		} catch {
			return { kind: "rejected", reason: "Chunk frame JSON is malformed." };
		}

		if (
			!frame
			|| typeof frame.transferId !== "string"
			|| !/^[0-9a-f]{32}$/i.test(frame.transferId)
			|| !Number.isInteger(frame.index)
			|| !Number.isInteger(frame.totalChunks)
			|| !Number.isInteger(frame.totalBytes)
			|| typeof frame.data !== "string"
			|| frame.totalBytes <= 0
			|| frame.totalBytes > getInteropMessageMaxSizeBytes()
			|| frame.totalBytes > InteropMessageHardMaxSizeBytes
			|| frame.totalChunks !== Math.ceil(frame.totalBytes / InteropMessageChunkDataSizeBytes)
			|| frame.index < 0
			|| frame.index >= frame.totalChunks
		) {
			return { kind: "rejected", reason: "Chunk frame metadata is invalid or exceeds the configured message limit." };
		}

		let data: Uint8Array;
		try {
			data = decodeBase64(frame.data);
		} catch {
			return { kind: "rejected", reason: "Chunk frame data is not valid base64." };
		}
		const expectedBytes = Math.min(
			InteropMessageChunkDataSizeBytes,
			frame.totalBytes - frame.index * InteropMessageChunkDataSizeBytes,
		);
		if (data.length !== expectedBytes)
			return { kind: "rejected", reason: "Chunk frame data length does not match its sequence metadata." };

		let assembly = this.assemblies.get(frame.transferId);
		if (!assembly) {
			const aggregateLimit = Math.min(
				InteropMessageHardMaxSizeBytes,
				getInteropMessageMaxSizeBytes() * 2,
			);
			if (
				this.assemblies.size >= MaximumConcurrentTransfers
				|| this.reservedBytes + frame.totalBytes > aggregateLimit
			)
				return { kind: "rejected", reason: "Too many web-message transfers are active." };
			assembly = {
				totalChunks: frame.totalChunks,
				totalBytes: frame.totalBytes,
				chunks: new Map(),
				receivedBytes: 0,
				lastUpdated: Date.now(),
			};
			this.assemblies.set(frame.transferId, assembly);
			this.reservedBytes += frame.totalBytes;
		}

		if (assembly.totalChunks !== frame.totalChunks || assembly.totalBytes !== frame.totalBytes) {
			this.removeAssembly(frame.transferId);
			return { kind: "rejected", reason: "Chunk metadata changed during reassembly." };
		}

		const previous = assembly.chunks.get(frame.index);
		if (previous) {
			if (!bytesEqual(previous, data)) {
				this.removeAssembly(frame.transferId);
				return { kind: "rejected", reason: "Conflicting duplicate web-message chunk." };
			}
			return { kind: "pending" };
		}

		assembly.chunks.set(frame.index, data);
		assembly.receivedBytes += data.length;
		assembly.lastUpdated = Date.now();
		if (assembly.receivedBytes > assembly.totalBytes) {
			this.removeAssembly(frame.transferId);
			return { kind: "rejected", reason: "Reassembled web message exceeded its declared size." };
		}
		if (assembly.chunks.size !== assembly.totalChunks) return { kind: "pending" };

		if (assembly.receivedBytes !== assembly.totalBytes) {
			this.removeAssembly(frame.transferId);
			return { kind: "rejected", reason: "Reassembled web message did not match its declared size." };
		}

		const complete = new Uint8Array(assembly.totalBytes);
		let offset = 0;
		for (let index = 0; index < assembly.totalChunks; index++) {
			const chunk = assembly.chunks.get(index);
			if (!chunk) {
				this.removeAssembly(frame.transferId);
				return { kind: "rejected", reason: "Reassembled web message is missing a chunk." };
			}
			complete.set(chunk, offset);
			offset += chunk.length;
		}
		this.removeAssembly(frame.transferId);

		try {
			return { kind: "complete", message: new TextDecoder("utf-8", { fatal: true }).decode(complete) };
		} catch {
			return { kind: "rejected", reason: "Reassembled web message is not valid UTF-8." };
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

function createTransferId(): string {
	const cryptoApi = globalThis.crypto as Crypto & { randomUUID?: () => string };
	if (typeof cryptoApi.randomUUID === "function")
		return cryptoApi.randomUUID().replace(/-/g, "");
	const bytes = new Uint8Array(16);
	cryptoApi.getRandomValues(bytes);
	return Array.from(bytes, (byte) => byte.toString(16).padStart(2, "0")).join("");
}

function encodeBase64(bytes: Uint8Array): string {
	let binary = "";
	for (let offset = 0; offset < bytes.length; offset += 0x8000) {
		binary += String.fromCharCode(...bytes.subarray(offset, Math.min(offset + 0x8000, bytes.length)));
	}
	return btoa(binary);
}

function decodeBase64(value: string): Uint8Array {
	const binary = atob(value);
	const bytes = new Uint8Array(binary.length);
	for (let index = 0; index < binary.length; index++) bytes[index] = binary.charCodeAt(index);
	return bytes;
}

function bytesEqual(left: Uint8Array, right: Uint8Array): boolean {
	if (left.length !== right.length) return false;
	return left.every((value, index) => value === right[index]);
}
