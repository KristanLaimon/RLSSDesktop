import type { TrainingMap } from "../map";

export type Body = { x: number; y: number; vx: number; vy: number };
export type Simulation = { ball: Body; car: Body; score: { left: number; right: number }; grounded: boolean };

export function NewSimulation(map: TrainingMap): Simulation {
	return { ball: { ...map.ball, vx: 0, vy: 0 }, car: { ...map.car, vx: 0, vy: 0 }, score: { left: 0, right: 0 }, grounded: false };
}

export function ResetPositions(sim: Simulation, map: TrainingMap): void {
	sim.ball = { ...map.ball, vx: 0, vy: 0 };
	sim.car = { ...map.car, vx: 0, vy: 0 };
	sim.grounded = false;
}

export function StepSimulation(sim: Simulation, map: TrainingMap, controls: { left: boolean; right: boolean; jump: boolean }, dt: number): void {
	dt = Math.min(Math.max(dt, 0), 1 / 30);
	const { ball, car } = sim;
	const radius = map.ball.radius;
	car.vx = (Number(controls.right) - Number(controls.left)) * 300;
	if (controls.jump && sim.grounded) { car.vy = -510; sim.grounded = false; }
	car.vy += 1000 * dt;
	car.x = Math.max(25, Math.min(map.field.width - 25, car.x + car.vx * dt));
	const carPreviousBottom = car.y + 15;
	car.y += car.vy * dt;
	sim.grounded = false;
	for (const platform of map.platforms) {
		if (car.vy >= 0 && car.x + 25 > platform.x && car.x - 25 < platform.x + platform.width &&
			carPreviousBottom <= platform.y && car.y + 15 >= platform.y) {
			car.y = platform.y - 15; car.vy = 0; sim.grounded = true;
		}
	}
	if (car.y + 15 >= map.field.floor) { car.y = map.field.floor - 15; car.vy = 0; sim.grounded = true; }
	if (car.y < 15) { car.y = 15; car.vy = 0; }

	ball.vy += 900 * dt;
	ball.x += ball.vx * dt;
	ball.y += ball.vy * dt;
	ball.vx *= Math.pow(0.995, dt * 60);
	if (ball.y < radius) { ball.y = radius; ball.vy = Math.abs(ball.vy) * 0.8; }
	if (ball.y > map.field.floor - radius) { ball.y = map.field.floor - radius; ball.vy = -Math.abs(ball.vy) * 0.75; }
	const inGoal = (goal: { top: number; height: number }): boolean => ball.y - radius >= goal.top && ball.y + radius <= goal.top + goal.height;
	if (ball.x < map.goals.left.depth + radius && !inGoal(map.goals.left)) {
		ball.x = map.goals.left.depth + radius; ball.vx = Math.abs(ball.vx) * 0.8;
	}
	if (ball.x > map.field.width - map.goals.right.depth - radius && !inGoal(map.goals.right)) {
		ball.x = map.field.width - map.goals.right.depth - radius; ball.vx = -Math.abs(ball.vx) * 0.8;
	}
	for (const p of map.platforms) {
		const x = Math.max(p.x, Math.min(ball.x, p.x + p.width));
		const y = Math.max(p.y, Math.min(ball.y, p.y + p.height));
		const dx = ball.x - x, dy = ball.y - y, distance = Math.hypot(dx, dy);
		if (distance < radius) {
			let nx = distance ? dx / distance : 0, ny = distance ? dy / distance : 0;
			let penetration = radius - distance;
			if (!distance) {
				const sides = [ball.x - p.x, p.x + p.width - ball.x, ball.y - p.y, p.y + p.height - ball.y];
				const nearest = Math.min(...sides), side = sides.indexOf(nearest);
				nx = side === 0 ? -1 : side === 1 ? 1 : 0;
				ny = side === 2 ? -1 : side === 3 ? 1 : 0;
				penetration += nearest;
			}
			ball.x += nx * penetration; ball.y += ny * penetration;
			const speed = ball.vx * nx + ball.vy * ny;
			if (speed < 0) { ball.vx -= 1.8 * speed * nx; ball.vy -= 1.8 * speed * ny; }
		}
	}
	const dx = ball.x - car.x, dy = ball.y - car.y;
	const distance = Math.hypot(dx, dy);
	if (distance < radius + 25 && distance > 0) {
		const nx = dx / distance, ny = dy / distance;
		ball.x = car.x + nx * (radius + 25); ball.y = car.y + ny * (radius + 25);
		const impact = Math.max(220, Math.abs(car.vx) + Math.abs(car.vy) * 0.5);
		ball.vx = nx * impact + car.vx * 0.5; ball.vy = ny * impact + car.vy * 0.3;
	}
	if (ball.x < radius && inGoal(map.goals.left)) { sim.score.right++; ResetPositions(sim, map); }
	else if (ball.x > map.field.width - radius && inGoal(map.goals.right)) { sim.score.left++; ResetPositions(sim, map); }
}
