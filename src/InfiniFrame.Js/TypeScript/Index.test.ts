// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
import { beforeEach, describe, expect, it, vi } from "vitest";
import { deleteTestProperty } from "./_testHelpers";

// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
describe("Index", () => {
	beforeEach(() => {
		deleteTestProperty(window, "__blazorCallbacks");
		deleteTestProperty(window, "__blazorDispatchHooked");
		deleteTestProperty(window, "infiniframe");
		deleteTestProperty(window, "chrome");
		vi.restoreAllMocks();
		vi.resetModules();
	});

	it("does not recreate the InfiniFrame API or resend startup messages when loaded twice", async () => {
		const postMessage = vi.fn();
		window.chrome = {
			webview: {
				postMessage,
				addEventListener: vi.fn(),
			},
		};

		await import("./Index");
		const firstInfiniFrame = window.infiniframe;

		vi.resetModules();
		await import("./Index");

		expect(window.infiniframe).toBe(firstInfiniFrame);
		// One host-ready message and one tunnel-support handshake are sent on the first load only.
		expect(postMessage).toHaveBeenCalledTimes(2);
	});
});
