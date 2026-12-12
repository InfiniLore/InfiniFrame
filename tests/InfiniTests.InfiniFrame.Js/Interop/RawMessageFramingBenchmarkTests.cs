// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using InfiniFrame.Js.Interop;

namespace InfiniTests.InfiniFrame.Js.Interop;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public class RawMessageFramingBenchmarkTests {
    private const int MaximumMessageSizeBytes = 64 * 1024 * 1024;
    private const int Iterations = 3;
    private static readonly int[] PayloadSizes = [64 * 1024, 1024 * 1024, 8 * 1024 * 1024];

    [Test]
    [DefaultTimeout(60_000)]
    public async Task ReportsHostFramingAndReassemblyMeasurements() {
        foreach (int payloadSize in PayloadSizes) {
            string payload = CreatePayload(payloadSize);
            string legacyEnvelope = JsonSerializer.Serialize(new {
                id = "benchmark",
                command = "Post",
                version = 2,
                data = payload
            });

            RawMessageFramingBenchmarkResult legacy = MeasureLegacy(legacyEnvelope);
            RawMessageFramingBenchmarkResult raw = MeasureRaw(payload);
            await Assert.That(legacy.FrameCount).IsGreaterThan(0);
            await Assert.That(raw.FrameCount).IsGreaterThan(0);
            await Assert.That(raw.WireBytes).IsLessThan(legacy.WireBytes);

            Console.WriteLine(
                $"Host message framing benchmark, payload={Encoding.UTF8.GetByteCount(payload):N0} UTF-8 bytes, "
                + $"iterations={Iterations}: "
                + $"legacy frames={legacy.FrameCount}, wire={legacy.WireBytes:N0} bytes, "
                + $"create={legacy.CreateMilliseconds:F2} ms, reassemble={legacy.ReassembleMilliseconds:F2} ms; "
                + $"raw frames={raw.FrameCount}, wire={raw.WireBytes:N0} bytes, "
                + $"create={raw.CreateMilliseconds:F2} ms, reassemble={raw.ReassembleMilliseconds:F2} ms."
            );
        }
    }

    private static RawMessageFramingBenchmarkResult MeasureLegacy(string message) {
        long createTicks = 0;
        long reassembleTicks = 0;
        long wireBytes = 0;
        int frameCount = 0;
        for (int iteration = 0; iteration < Iterations; iteration++) {
            var createTimer = Stopwatch.StartNew();
            IReadOnlyList<string> frames = InteropMessageChunkProtocol.CreateFrames(message);
            createTimer.Stop();
            createTicks += createTimer.ElapsedTicks;
            if (iteration == 0) {
                frameCount = frames.Count;
                wireBytes = frames.Sum(static frame => Encoding.UTF8.GetByteCount(frame));
            }

            var reassembler = new InteropMessageChunkReassembler();
            var reassembleTimer = Stopwatch.StartNew();
            InteropMessageChunkResult result = default;
            foreach (string frame in frames) {
                result = reassembler.Add(frame, MaximumMessageSizeBytes, "app://localhost");
                if (result.IsInvalid)
                    throw new InvalidOperationException(result.Error);
            }
            reassembleTimer.Stop();
            reassembleTicks += reassembleTimer.ElapsedTicks;
            if (!result.IsComplete || !string.Equals(result.Message, message, StringComparison.Ordinal))
                throw new InvalidOperationException("The legacy framing benchmark failed to reassemble its message.");
        }

        return new RawMessageFramingBenchmarkResult(
            frameCount,
            wireBytes,
            ToMilliseconds(createTicks),
            ToMilliseconds(reassembleTicks)
        );
    }

    private static RawMessageFramingBenchmarkResult MeasureRaw(string message) {
        long createTicks = 0;
        long reassembleTicks = 0;
        long wireBytes = 0;
        int frameCount = 0;
        for (int iteration = 0; iteration < Iterations; iteration++) {
            var createTimer = Stopwatch.StartNew();
            IReadOnlyList<string> frames = RawMessageChunkProtocol.CreateFrames(message, MaximumMessageSizeBytes);
            createTimer.Stop();
            createTicks += createTimer.ElapsedTicks;
            if (iteration == 0) {
                frameCount = frames.Count;
                wireBytes = frames.Sum(static frame => Encoding.UTF8.GetByteCount(frame));
            }

            var reassembler = new RawMessageChunkReassembler();
            var reassembleTimer = Stopwatch.StartNew();
            RawMessageChunkResult result = default;
            foreach (string frame in frames) {
                result = reassembler.Add(frame, MaximumMessageSizeBytes, "app://localhost");
                if (result.IsInvalid)
                    throw new InvalidOperationException(result.Error);
            }
            reassembleTimer.Stop();
            reassembleTicks += reassembleTimer.ElapsedTicks;
            if (!result.IsComplete || !string.Equals(result.Message, message, StringComparison.Ordinal))
                throw new InvalidOperationException("The raw framing benchmark failed to reassemble its message.");
        }

        return new RawMessageFramingBenchmarkResult(
            frameCount,
            wireBytes,
            ToMilliseconds(createTicks),
            ToMilliseconds(reassembleTicks)
        );
    }

    private static string CreatePayload(int bodyLength)
        => $"ck:http\n{{\"method\":\"POST\",\"path\":\"/api/data\",\"body\":\"{new string('x', bodyLength)}\"}}";

    private static double ToMilliseconds(long stopwatchTicks)
        => stopwatchTicks * 1000d / Stopwatch.Frequency;

}
