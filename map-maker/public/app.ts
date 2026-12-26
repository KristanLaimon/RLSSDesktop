import { ValidateMap } from "../map.js";
import { NewSimulation, ResetPositions, StepSimulation } from "./physics.js";
import type { TrainingMap } from "../map";

const el = <T extends HTMLElement>(selector: string): T => {
	const element = document.querySelector<T>(selector);
	if (!element) throw new Error(`Missing element ${selector}`);
	return element;
};
const canvas = el<HTMLCanvasElement>("#field");
const ctx = canvas.getContext("2d");
if (!ctx) throw new Error("Canvas is unavailable.");
const drawing: CanvasRenderingContext2D = ctx;
const nameInput = el<HTMLInputElement>("#map-name");
const leftInput = el<HTMLInputElement>("#left-top");
const rightInput = el<HTMLInputElement>("#right-top");
const status = el<HTMLElement>("#status");
const list = el<HTMLElement>("#platform-list");
const keys = new Set<string>();
let map: TrainingMap;
let simulation: ReturnType<typeof NewSimulation>;
let selected = "ball";
let testing = false;
let dragging = false;
let previousFrame = 0;

function Message(text: string, error = false): void {
	status.textContent = text;
	status.classList.toggle("error", error);
}

function UpdateControls(): void {
	nameInput.value = map.name;
	el("#title").textContent = map.name;
	for (const [side, input] of [["left", leftInput], ["right", rightInput]] as const) {
		input.max = String(map.field.floor - map.goals[side].height);
		input.value = String(map.goals[side].top);
		el(`#${side}-value`).textContent = `${Math.round(map.goals[side].top)} u`;
	}
	document.querySelectorAll<HTMLButtonElement>("[data-select]").forEach((button) => button.classList.toggle("active", button.dataset.select === selected));
	list.replaceChildren();
	map.platforms.forEach((_, index) => {
		const row = document.createElement("div");
		row.className = `platform-row${selected === `platform-${index}` ? " active" : ""}`;
		const button = document.createElement("button");
		button.className = "object";
		button.type = "button";
		button.innerHTML = `<span class="object-icon platform-icon">━</span><span><b>Platform ${index + 1}</b><small>Drag to reposition</small></span>`;
		button.addEventListener("click", () => { selected = `platform-${index}`; UpdateControls(); });
		const remove = document.createElement("button");
		remove.className = "remove"; remove.type = "button"; remove.textContent = "×"; remove.setAttribute("aria-label", `Remove platform ${index + 1}`);
		remove.addEventListener("click", () => { map.platforms.splice(index, 1); selected = "ball"; UpdateControls(); });
		row.append(button, remove); list.append(row);
	});
}

function SetMap(value: unknown): void {
	map = ValidateMap(value);
	canvas.style.aspectRatio = `${map.field.width} / ${map.field.height}`;
	el("#field-size").textContent = `${map.field.width} × ${map.field.height}`;
	simulation = NewSimulation(map);
	selected = "ball";
	UpdateControls();
}

function SetMode(next: boolean): void {
	testing = next; dragging = false; keys.clear();
	if (next) simulation = NewSimulation(map);
	for (const [id, active] of [["#edit", !next], ["#test", next]] as const) {
		const button = el<HTMLButtonElement>(id); button.classList.toggle("selected", active); button.setAttribute("aria-pressed", String(active));
	}
	el("#mode-label").textContent = next ? "TEST MODE" : "EDIT MODE";
	el("#canvas-status").textContent = next ? "BROWSER SIMULATION" : "LIVE PREVIEW";
	el("#canvas-hint").textContent = next ? "A / D to drive · SPACE to jump · R to reset" : "↗  Drag a selected object to place it";
	el("#touch-controls").hidden = !next;
	canvas.style.cursor = next ? "default" : "crosshair";
	if (next) canvas.focus();
}

function DrawGoal(side: "left" | "right"): void {
	const g = map.goals[side], right = side === "right", x = right ? map.field.width - g.depth : 0;
	const color = right ? "#ffae72" : "#70d8ff";
	drawing.fillStyle = right ? "#4b3027" : "#193c4b";
	drawing.fillRect(x, g.top, g.depth, g.height);
	drawing.strokeStyle = right ? "#aa664a" : "#3c8397"; drawing.lineWidth = 2;
	for (let y = g.top + 20; y < g.top + g.height; y += 24) { drawing.beginPath(); drawing.moveTo(x, y); drawing.lineTo(x + g.depth, y); drawing.stroke(); }
	for (let dx = 18; dx < g.depth; dx += 24) { drawing.beginPath(); drawing.moveTo(x + dx, g.top); drawing.lineTo(x + dx, g.top + g.height); drawing.stroke(); }
	drawing.strokeStyle = color; drawing.lineWidth = 8; drawing.beginPath();
	const edge = right ? x : x + g.depth;
	drawing.moveTo(edge, 0); drawing.lineTo(edge, g.top); drawing.lineTo(right ? map.field.width : 0, g.top);
	drawing.moveTo(edge, map.field.floor); drawing.lineTo(edge, g.top + g.height); drawing.lineTo(right ? map.field.width : 0, g.top + g.height); drawing.stroke();
}

function Draw(): void {
	const { width: w, height: h, floor } = map.field;
	if (canvas.width !== w || canvas.height !== h) { canvas.width = w; canvas.height = h; }
	const gradient = drawing.createLinearGradient(0, 0, 0, floor);
	gradient.addColorStop(0, "#1b3034"); gradient.addColorStop(1, "#25423d");
	drawing.fillStyle = gradient; drawing.fillRect(0, 0, w, h);
	drawing.strokeStyle = "#9eccb90e"; drawing.lineWidth = 1;
	for (let x = 0; x < w; x += 50) { drawing.beginPath(); drawing.moveTo(x, 0); drawing.lineTo(x, floor); drawing.stroke(); }
	for (let y = 0; y < floor; y += 50) { drawing.beginPath(); drawing.moveTo(0, y); drawing.lineTo(w, y); drawing.stroke(); }
	drawing.strokeStyle = "#a8d0bc33"; drawing.lineWidth = 2; drawing.setLineDash([9, 10]); drawing.beginPath(); drawing.moveTo(w / 2, 0); drawing.lineTo(w / 2, floor); drawing.stroke(); drawing.setLineDash([]);
	drawing.beginPath(); drawing.arc(w / 2, floor, 140, Math.PI, 0); drawing.stroke();
	DrawGoal("left"); DrawGoal("right");
	map.platforms.forEach((p, index) => {
		drawing.fillStyle = "#3c4c49"; drawing.fillRect(p.x, p.y, p.width, p.height);
		drawing.fillStyle = !testing && selected === `platform-${index}` ? "#d9ff5c" : "#91a99b"; drawing.fillRect(p.x, p.y, p.width, 5);
	});
	drawing.fillStyle = "#789f73"; drawing.fillRect(0, floor, w, h - floor);
	drawing.fillStyle = "#b5d896"; drawing.fillRect(0, floor, w, 7);
	drawing.fillStyle = "#1c3027"; drawing.fillRect(0, floor + 30, w, Math.max(0, h - floor - 30));
	const ball = testing ? simulation.ball : map.ball;
	const car = testing ? simulation.car : map.car;
	if (!testing) {
		drawing.strokeStyle = "#d9ff5c"; drawing.lineWidth = 2; drawing.setLineDash([5, 5]);
		if (selected === "ball") { drawing.beginPath(); drawing.arc(ball.x, ball.y, map.ball.radius + 9, 0, Math.PI * 2); drawing.stroke(); }
		if (selected === "car") drawing.strokeRect(car.x - 38, car.y - 30, 76, 60);
		drawing.setLineDash([]);
	}
	drawing.fillStyle = "#eff4e8"; drawing.beginPath(); drawing.arc(ball.x, ball.y, map.ball.radius, 0, Math.PI * 2); drawing.fill();
	drawing.strokeStyle = "#82938f"; drawing.lineWidth = 3; drawing.beginPath(); drawing.arc(ball.x, ball.y, map.ball.radius * .65, 0, Math.PI * 2); drawing.stroke();
	drawing.fillStyle = "#d9ff5c"; drawing.beginPath(); drawing.roundRect(car.x - 30, car.y - 13, 60, 23, 7); drawing.fill();
	drawing.fillStyle = "#293835"; drawing.fillRect(car.x - 8, car.y - 18, 24, 9);
	drawing.fillStyle = "#101819"; for (const x of [car.x - 18, car.x + 18]) { drawing.beginPath(); drawing.arc(x, car.y + 10, 8, 0, Math.PI * 2); drawing.fill(); }
	if (testing) { drawing.font = "bold 26px system-ui"; drawing.textAlign = "center"; drawing.fillStyle = "#e8f0e8"; drawing.fillText(`${simulation.score.left}   :   ${simulation.score.right}`, w / 2, 45); drawing.textAlign = "start"; }
}

function Frame(time: number): void {
	if (map) {
		if (testing && previousFrame) StepSimulation(simulation, map, { left: keys.has("a") || keys.has("arrowleft"), right: keys.has("d") || keys.has("arrowright"), jump: keys.has(" ") || keys.has("arrowup") }, (time - previousFrame) / 1000);
		Draw();
	}
	previousFrame = time; requestAnimationFrame(Frame);
}

function Point(event: PointerEvent): { x: number; y: number } {
	const rect = canvas.getBoundingClientRect();
	return { x: (event.clientX - rect.left) * map.field.width / rect.width, y: (event.clientY - rect.top) * map.field.height / rect.height };
}
const clamp = (n: number, min: number, max: number): number => Math.max(min, Math.min(max, n));
function MoveSelected(x: number, y: number): void {
	if (selected === "ball") { map.ball.x = clamp(x, map.ball.radius, map.field.width - map.ball.radius); map.ball.y = clamp(y, map.ball.radius, map.field.floor - map.ball.radius); }
	else if (selected === "car") { map.car.x = clamp(x, 25, map.field.width - 25); map.car.y = clamp(y, 15, map.field.floor - 15); }
	else { const platform = map.platforms[Number(selected.slice(9))]; if (platform) { platform.x = clamp(x - platform.width / 2, 0, map.field.width - platform.width); platform.y = clamp(y, 0, map.field.floor - platform.height); } }
	el("#coordinate").textContent = `X ${Math.round(x)}  /  Y ${Math.round(y)}`;
}
canvas.addEventListener("pointerdown", (event) => {
	if (testing) return;
	const point = Point(event);
	for (let i = map.platforms.length - 1; i >= 0; i--) {
		const p = map.platforms[i];
		if (point.x >= p.x && point.x <= p.x + p.width && point.y >= p.y - 12 && point.y <= p.y + p.height + 12) { selected = `platform-${i}`; break; }
	}
	if (Math.hypot(point.x - map.ball.x, point.y - map.ball.y) <= map.ball.radius + 15) selected = "ball";
	if (Math.hypot(point.x - map.car.x, point.y - map.car.y) <= 40) selected = "car";
	dragging = true; canvas.setPointerCapture(event.pointerId); UpdateControls();
});
canvas.addEventListener("pointermove", (event) => {
	if (!dragging || testing) return;
	const p = Point(event);
	MoveSelected(p.x, p.y);
});
for (const type of ["pointerup", "pointercancel", "lostpointercapture"]) canvas.addEventListener(type, () => { dragging = false; });
canvas.addEventListener("keydown", (event) => {
	if (testing || !["ArrowLeft", "ArrowRight", "ArrowUp", "ArrowDown"].includes(event.key)) return;
	event.preventDefault();
	const step = event.shiftKey ? 1 : 10;
	const dx = (Number(event.key === "ArrowRight") - Number(event.key === "ArrowLeft")) * step;
	const dy = (Number(event.key === "ArrowDown") - Number(event.key === "ArrowUp")) * step;
	if (selected === "ball") MoveSelected(map.ball.x + dx, map.ball.y + dy);
	else if (selected === "car") MoveSelected(map.car.x + dx, map.car.y + dy);
	else { const platform = map.platforms[Number(selected.slice(9))]; if (platform) MoveSelected(platform.x + platform.width / 2 + dx, platform.y + dy); }
});

nameInput.addEventListener("input", () => { map.name = nameInput.value; el("#title").textContent = map.name || "Untitled map"; });
for (const [side, input] of [["left", leftInput], ["right", rightInput]] as const) input.addEventListener("input", () => { map.goals[side].top = Number(input.value); UpdateControls(); });
document.querySelectorAll<HTMLButtonElement>("[data-select]").forEach((button) => button.addEventListener("click", () => { selected = button.dataset.select || "ball"; UpdateControls(); }));
el<HTMLButtonElement>("#add-platform").addEventListener("click", () => {
	if (map.platforms.length >= 20) { Message("A map can have at most 20 platforms.", true); return; }
	map.platforms.push({ x: map.field.width / 2 - 100, y: map.field.floor - 170, width: 200, height: 20 }); selected = `platform-${map.platforms.length - 1}`; UpdateControls();
});
el<HTMLButtonElement>("#edit").addEventListener("click", () => SetMode(false));
el<HTMLButtonElement>("#test").addEventListener("click", () => SetMode(true));
window.addEventListener("keydown", (event) => {
	if (!testing || event.target instanceof HTMLInputElement) return;
	const key = event.key.toLowerCase(); if (["a", "d", "arrowleft", "arrowright", "arrowup", " ", "r"].includes(key)) event.preventDefault();
	if (key === "r") ResetPositions(simulation, map); else keys.add(key);
});
window.addEventListener("keyup", (event) => keys.delete(event.key.toLowerCase()));
window.addEventListener("blur", () => keys.clear());
document.querySelectorAll<HTMLButtonElement>("[data-control]").forEach((button) => {
	const key = button.dataset.control || " ";
	button.addEventListener("pointerdown", (event) => { event.preventDefault(); button.setPointerCapture(event.pointerId); keys.add(key); });
	for (const type of ["pointerup", "pointercancel", "lostpointercapture"]) button.addEventListener(type, () => keys.delete(key));
});
el<HTMLInputElement>("#import").addEventListener("change", async (event) => {
	const input = event.currentTarget as HTMLInputElement, file = input.files?.[0]; if (!file) return;
	try { if (file.size > 65536) throw new Error("Map is too large."); SetMap(JSON.parse((await file.text()).replace(/^\uFEFF/, ""))); SetMode(false); Message(`Imported ${file.name}.`); }
	catch (error) { Message(error instanceof Error ? error.message : "Could not import map.", true); }
	input.value = "";
});
el<HTMLButtonElement>("#save").addEventListener("click", async () => {
	try {
		const valid = ValidateMap(map);
		const response = await fetch("/api/maps", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(valid) });
		const result = await response.json() as { filename?: string; error?: string };
		if (!response.ok || !result.filename) throw new Error(result.error || "Could not save map.");
		Message(`Saved to map-maker/maps/${result.filename}`);
	} catch (error) { Message(error instanceof Error ? error.message : "Could not save map.", true); }
});

try {
	const response = await fetch("/api/example");
	if (!response.ok) throw new Error("Could not load the example map.");
	SetMap(await response.json()); requestAnimationFrame(Frame);
} catch (error) { Message(error instanceof Error ? error.message : "Could not load the editor.", true); }
