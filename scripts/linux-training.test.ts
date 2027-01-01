import { expect, test } from "bun:test";
import { PrepareTrainingMap } from "./linux-training";
import map from "../map-maker/examples/highline.rlssmap" with { type: "json" };

test("prepares the existing version 1 training map", async () => {
	const value = await Bun.file(new URL("../maps/floating-goals.rlssmap", import.meta.url)).json();
	expect(PrepareTrainingMap(value)).toEqual({ arena: value.arena, gameMode: value.gameMode });
});

test("serializes version 2 geometry in runtime order", () => {
	const result = PrepareTrainingMap(map);
	expect(result.runtimeData?.split(" ").map(Number)).toEqual([
		map.field.width, map.field.height, map.field.floor, map.ball.x, map.ball.y, map.ball.radius, map.car.x, map.car.y,
		map.goals.left.top, map.goals.left.height, map.goals.left.depth, map.goals.right.top, map.goals.right.height,
		map.goals.right.depth, map.platforms.length, ...map.platforms.flatMap((platform) => [platform.x, platform.y, platform.width, platform.height]),
	]);
});

test("rejects malformed maps", () => {
	expect(() => PrepareTrainingMap({ version: 1, arena: "../bad", gameMode: "/Game/Good" })).toThrow();
	expect(() => PrepareTrainingMap({ ...map, field: { ...map.field, width: 1 } })).toThrow();
	expect(() => PrepareTrainingMap({ ...map, extra: true })).toThrow();
});
