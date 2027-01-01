import { access, mkdir, readFile, writeFile } from "node:fs/promises";
import { constants } from "node:fs";
import { dirname, extname, resolve } from "node:path";
import { ValidateMap } from "../map-maker/map";

const DEFAULT_ARENA = "/Game/RL2D/Maps/Arenas/SC_Field/Stadium_Basic_P.Stadium_Basic_P";
const DEFAULT_MODE = "/Game/RL2D/Core/GameModes/Soccar/Variants/BP_Soccar_FloatingGoals.BP_Soccar_FloatingGoals_C";
const ASSET_PATH = /^\/Game\/[A-Za-z0-9_/]+(?:\.[A-Za-z0-9_]+)?$/;

export function PrepareTrainingMap(value: unknown): { arena: string; gameMode: string; runtimeData?: string } {
	if (!value || typeof value !== "object" || Array.isArray(value)) throw new Error("Invalid map");
	const map = value as Record<string, unknown>;
	if (map.version === 1) {
		if (Object.keys(map).sort().join(",") !== "arena,gameMode,version" ||
			typeof map.arena !== "string" || !ASSET_PATH.test(map.arena) ||
			typeof map.gameMode !== "string" || !ASSET_PATH.test(map.gameMode)) throw new Error("Invalid version 1 map");
		return { arena: map.arena, gameMode: map.gameMode };
	}
	const validated = ValidateMap(value);
	const { field, ball, car, goals, platforms } = validated;
	const values = [field.width, field.height, field.floor, ball.x, ball.y, ball.radius, car.x, car.y];
	for (const goal of [goals.left, goals.right]) values.push(goal.top, goal.height, goal.depth);
	values.push(platforms.length);
	for (const platform of platforms) values.push(platform.x, platform.y, platform.width, platform.height);
	return { arena: DEFAULT_ARENA, gameMode: DEFAULT_MODE, runtimeData: values.join(" ") };
}

async function RunTraining(): Promise<void> {
	const root = resolve(import.meta.dir, "..");
	const runtime = resolve(root, ".cache/linux/lunaria");
	const apk = resolve(process.env.RLSS_APK ?? resolve(root, "RL_Sideswipe.apk"));
	const mapPath = resolve(process.argv[2] ?? resolve(root, "maps/floating-goals.rlssmap"));
	if (process.argv.length > 3 || extname(mapPath).toLowerCase() !== ".rlssmap") throw new Error("Expected one .rlssmap file");
	await access(runtime, constants.X_OK);
	await access(apk, constants.R_OK);
	const map = PrepareTrainingMap(JSON.parse((await readFile(mapPath, "utf8")).replace(/^\uFEFF/, "")));
	const dataRoot = resolve(root, ".cache/linux/rlssmap-data");
	const env: Record<string, string | undefined> = { ...process.env, LD_LIBRARY_PATH: [resolve(root, ".cache/linux/sdl3/lib"), resolve(root, "src/runtime"), process.env.LD_LIBRARY_PATH].filter(Boolean).join(":"),
		LUNARIA_FRAMEWORK_RES: resolve(root, "src/runtime/framework-res"), LUNARIA_SYSLIB_DIR: resolve(root, "src/syslib-arm64"),
		LUNARIA_OPENH264: resolve(root, "src/runtime/libopenh264.so"),
		LUNARIA_CACHE_DIR: process.env.LUNARIA_CACHE_DIR || resolve(root, ".cache/linux/apk-cache"),
		LUNARIA_GUEST_LIBC: "0", LUNARIA_GL_BATCH: "1", LUNARIA_A64_FASTMEM: "1", LUNARIA_SIDESWIPE_ASTC: "1",
		LUNARIA_RESIZE_MODE: "fit", LUNARIA_NET: "0", LUNARIA_RLSSMAP: "1" };
	delete env.LUNARIA_RLSSMAP_DATA;
	delete env.LUNARIA_RLSSDESK_PRESENCE;
	if (map.runtimeData) {
		env.LUNARIA_RLSSMAP_DATA = map.runtimeData;
		const check = Bun.spawn([runtime, "--rlssmap-capabilities"], { cwd: resolve(root, "src"), env, stdout: "pipe", stderr: "ignore" });
		const capabilities = await new Response(check.stdout).text();
		if (await check.exited !== 0 || !capabilities.split(/\s+/).includes("rlssmap-v2")) throw new Error("Runtime does not support version 2 maps");
		Object.assign(env, { LUNARIA_RLSSDESK_PRESENCE: "1" });
	}
	const config = resolve(dataRoot, "data/com.Psyonix.RL2D/files/UE4Game/RL2D/RL2D/Saved/Config/Android/Engine.ini");
	await mkdir(dirname(config), { recursive: true });
	await writeFile(config, `[/Script/EngineSettings.GameMapsSettings]\nGameDefaultMap=${map.arena}\nLocalMapOptions=?game=${map.gameMode}\n`);
	const game = Bun.spawn([runtime, "--data-root", dataRoot, apk], { cwd: resolve(root, "src"), env, stdin: "inherit", stdout: "inherit", stderr: "inherit" });
	process.exitCode = await game.exited;
}

if (import.meta.main) RunTraining().catch((error: unknown) => { console.error(error); process.exitCode = 1; });
