import { afterAll, describe, expect, test } from "bun:test";
import { mkdtemp, readdir, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { ValidateMap } from "./map";
import { CreateHandler } from "./server";
import { NewSimulation, StepSimulation } from "./public/physics";

const example = ValidateMap(JSON.parse((await Bun.file(join(import.meta.dir, "examples/highline.rlssmap")).text()).replace(/^\uFEFF/, "")));
const directory = await mkdtemp(join(tmpdir(), "rlssmap-test-"));
afterAll(async () => { await rm(directory, { recursive: true, force: true }); });

describe("custom training maps", () => {
	test("validates geometry and rejects out-of-bounds objects", () => {
		expect(example.goals.left.top).not.toBe(example.goals.right.top);
		expect(example.platforms).toHaveLength(1);
		expect(() => ValidateMap({ ...example, ball: { ...example.ball, x: -1 } })).toThrow();
		expect(() => ValidateMap({ ...example, goals: { ...example.goals, left: { ...example.goals.left, height: 1000 } } })).toThrow();
		expect(() => ValidateMap({ ...example, unknown: true })).toThrow();
		expect(() => ValidateMap({ ...example, platforms: [{ ...example.platforms[0], depth: 2 }] })).toThrow();
	});
	test("the test simulation scores through the raised goal and bounces off the wall below it", () => {
		const sim = NewSimulation(example);
		sim.ball.x = example.ball.radius + 2;
		sim.ball.y = example.goals.left.top + example.goals.left.height / 2;
		sim.ball.vx = -300;
		StepSimulation(sim, example, { left: false, right: false, jump: false }, 1 / 30);
		expect(sim.score.right).toBe(1);
		sim.ball.x = example.goals.left.depth + example.ball.radius + 1;
		sim.ball.y = example.field.floor - example.ball.radius;
		sim.ball.vx = -300;
		StepSimulation(sim, example, { left: false, right: false, jump: false }, 1 / 30);
		expect(sim.ball.vx).toBeGreaterThan(0);
	});
	test("a ball placed inside a platform is moved out of the surface", () => {
		const sim = NewSimulation(example);
		const platform = example.platforms[0]!;
		sim.ball.x = platform.x + platform.width / 2;
		sim.ball.y = platform.y + platform.height / 2;
		StepSimulation(sim, example, { left: false, right: false, jump: false }, 0);
		expect(sim.ball.y).toBe(platform.y - example.ball.radius);
	});
	test("saves a new validated map and blocks cross-origin writes", async () => {
		const handler = CreateHandler(directory);
		const options = { method: "POST", headers: { "content-type": "application/json", origin: "http://127.0.0.1:3000" }, body: JSON.stringify(example) };
		const response = await handler(new Request("http://127.0.0.1:3000/api/maps", options));
		expect(response.status).toBe(201);
		const saved = await readdir(directory);
		expect(saved).toHaveLength(1);
		expect(ValidateMap(JSON.parse(await Bun.file(join(directory, saved[0]!)).text()))).toEqual(example);
		const forbidden = await handler(new Request("http://127.0.0.1:3000/api/maps", { ...options, headers: { ...options.headers, origin: "https://example.com" } }));
		expect(forbidden.status).toBe(403);
		const oversized = await handler(new Request("http://127.0.0.1:3000/api/maps", { ...options, body: " ".repeat(65537) }));
		expect(oversized.status).toBe(413);
		const invalid = await handler(new Request("http://127.0.0.1:3000/api/maps", { ...options, body: JSON.stringify({ ...example, unknown: true }) }));
		expect(invalid.status).toBe(400);
	});
});
