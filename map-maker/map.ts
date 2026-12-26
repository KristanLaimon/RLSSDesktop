export type Goal = { top: number; height: number; depth: number };
export type Platform = { x: number; y: number; width: number; height: number };
export type TrainingMap = {
	version: 2;
	name: string;
	field: { width: number; height: number; floor: number };
	ball: { x: number; y: number; radius: number };
	car: { x: number; y: number };
	goals: { left: Goal; right: Goal };
	platforms: Platform[];
};

export class InvalidMapError extends Error {}

export function ValidateMap(value: unknown): TrainingMap {
	const fields = (object: unknown, allowed: string[], label: string): void => {
		if (!object || typeof object !== "object" || Array.isArray(object) || Object.keys(object).some((key) => !allowed.includes(key))) {
			throw new InvalidMapError(`${label} contains unsupported fields or has an invalid shape.`);
		}
	};
	fields(value, ["version", "name", "field", "ball", "car", "goals", "platforms"], "Map");
	const map = value as TrainingMap;
	const number = (n: unknown, min: number, max: number, label: string): number => {
		if (typeof n !== "number" || !Number.isFinite(n) || n < min || n > max) {
			throw new InvalidMapError(`${label} must be between ${min} and ${max}.`);
		}
		return n;
	};
	if (map.version !== 2 || typeof map.name !== "string" || !map.name.trim() || map.name.length > 80) {
		throw new InvalidMapError("A version 2 map needs a name of up to 80 characters.");
	}
	if (!map.field || !map.ball || !map.car || !map.goals || !map.goals.left || !map.goals.right || !Array.isArray(map.platforms)) {
		throw new InvalidMapError("Map is missing field, ball, car, goals, or platforms.");
	}
	fields(map.field, ["width", "height", "floor"], "Field");
	fields(map.ball, ["x", "y", "radius"], "Ball");
	fields(map.car, ["x", "y"], "Car");
	fields(map.goals, ["left", "right"], "Goals");
	const width = number(map.field.width, 600, 2400, "Field width");
	const height = number(map.field.height, 400, 1400, "Field height");
	if (!Number.isInteger(width) || !Number.isInteger(height)) throw new InvalidMapError("Field dimensions must be whole numbers.");
	const floor = number(map.field.floor, 250, height - 20, "Floor");
	const radius = number(map.ball.radius, 12, 80, "Ball radius");
	const goal = (g: Goal, label: string): Goal => {
		fields(g, ["top", "height", "depth"], label);
		const top = number(g.top, 0, floor - 50, `${label} top`);
		return { top, height: number(g.height, 50, floor - top, `${label} height`), depth: number(g.depth, 40, width / 4, `${label} depth`) };
	};
	if (map.platforms.length > 20) throw new InvalidMapError("A map can have at most 20 platforms.");
	return {
		version: 2, name: map.name.trim(), field: { width, height, floor },
		ball: { x: number(map.ball.x, radius, width - radius, "Ball x"), y: number(map.ball.y, radius, floor - radius, "Ball y"), radius },
		car: { x: number(map.car.x, 25, width - 25, "Car x"), y: number(map.car.y, 15, floor - 15, "Car y") },
		goals: { left: goal(map.goals.left, "Left goal"), right: goal(map.goals.right, "Right goal") },
		platforms: map.platforms.map((p, i) => {
			fields(p, ["x", "y", "width", "height"], `Platform ${i + 1}`);
			const x = number(p.x, 0, width - 20, `Platform ${i + 1} x`);
			const y = number(p.y, 0, floor - 5, `Platform ${i + 1} y`);
			return { x, y, width: number(p.width, 20, width - x, `Platform ${i + 1} width`), height: number(p.height, 5, floor - y, `Platform ${i + 1} height`) };
		}),
	};
}
