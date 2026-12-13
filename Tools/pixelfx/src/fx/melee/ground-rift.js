// ProjectOne 추가 이펙트 — 땅 갈라짐 (탑다운, 원점 = 시전자 몸 중앙, 오른쪽 = 전방)
// 길이 length, 폭 width 의 직선 범위를 덮는다: 가운데 균열이 앞으로 쩍 벌어지고, 틈에서 빛과 돌 조각이 양옆 폭 끝까지 터져 나온 뒤 식는다.
import { Rng, fit, clamp, smooth, ease, WHITE } from "../../core/index.js";
import { Streaks, flash } from "./_p1.js";

export const meta = {
	name: "Ground rift",
	desc: "Seen from above, the ground splits open down a straight lane: a jagged molten crack races forward, side cracks fork out, light and rock shards erupt to the lane's edges, then the rift cools and closes.",
	tags: ["melee", "earth", "crack", "explosion", "line", "directional", "skill", "one-shot"],
	size: [212, 136],
	origin: [16, 68],
	duration: 0.7,
	loop: false,
	fps: 30,
	bg: "dark",
	options: {
		palette: ["#1f0b10", "#8c1d1c", "#cc3a1a", "#f2701f", "#ffae35", "#ffe27a", "#fff8d6", "#ffffff"],
		length: 176, // 범위 길이(px, 1유닛 = 32px)
		width: 96, // 범위 폭(px)
		seed: 6,
	},
};

const OPEN = 0.1; // 끝까지 갈라지는 시간

export function create(o) {
	const C = fit(o.palette, 8), n = C.length, Rg = new Rng(o.seed);
	const L = o.length, h = o.width / 2;
	const rocks = new Streaks(["#15100f", "#2c2320", "#4d3f38", "#7a685c"]);
	const embers = new Streaks(C.slice(1));

	// 가운데 균열의 꺾인 중심선 — x 마다 높이
	const mid = [];
	let y = 0, vy = 0;
	for (let x = 0; x <= L; x++) {
		if (x % 9 === 0) vy = clamp(Rg.range(-0.7, 0.7) - y * 0.06, -0.8, 0.8);
		y += vy;
		mid.push(y);
	}

	// 옆으로 뻗는 가지 균열 — 시작 x, 방향, 꺾인 점들
	const forks = [];
	for (let x = 10, side = 1; x < L - 12; x += Rg.range(11, 17), side = -side) {
		const pts = [[x, mid[Math.round(x)]]], reach = h * Rg.range(0.6, 0.98);
		let fx = x, fy = mid[Math.round(x)];
		while (Math.abs(fy) < reach) {
			fx = Math.min(L - 2, fx + Rg.range(2, 8));
			fy += side * Rg.range(5, 9);
			pts.push([fx, clamp(fy, -h, h)]);
		}
		forks.push({ x, pts });
	}

	// 불길 혓바닥의 길이(폭 대비) — 양옆 각각 x 마다. 뾰족한 산 모양이 이어진다
	const tongues = [[], []];
	for (const row of tongues) {
		for (let x = 0; x <= L; ) {
			const w = Rg.range(7, 15), peak = Rg.range(0.65, 1);
			for (let i = 0; i < w && x <= L; i++, x++) {
				row.push(peak * (0.35 + 0.65 * Math.pow(1 - Math.abs((i / w) * 2 - 1), 0.8)));
			}
		}
	}

	// 폭발 지점 — 앞으로 차례로 돌과 불씨를 뿌린다
	const bursts = [];
	for (let i = 0; i < 7; i++) {
		const bx = ((i + 0.6) / 7) * L;
		bursts.push({ x: bx, y: mid[Math.round(bx)], at: (bx / L) * OPEN, done: false });
	}

	let t = 0;
	return {
		update(dt) {
			t += dt;
			for (const b of bursts) {
				if (b.done || t < b.at) continue;
				b.done = true;
				for (let i = 0; i < 9; i++) {
					const side = i % 2 ? 1 : -1, sp = Rg.range(130, 330);
					embers.add(b.x + Rg.range(-8, 8), b.y, Rg.range(-50, 90), side * sp, Rg.range(0.18, 0.4), 6, 6.5);
				}
				for (let i = 0; i < 5; i++) {
					const side = i % 2 ? 1 : -1;
					rocks.add(b.x + Rg.range(-9, 9), b.y, Rg.range(-40, 70), side * Rg.range(90, 260), Rg.range(0.28, 0.5), 3, 6, 0, 0);
				}
			}
			embers.update(dt);
			rocks.update(dt);
		},
		draw(p) {
			const end = L * ease.outQuad(clamp(t / OPEN));
			const cool = smooth(0.1, 0.55, t), fade = 1 - smooth(0.48, 0.7, t);
			const gape = (0.4 + 0.6 * ease.outQuad(clamp(t / (OPEN + 0.04)))) * (1 - 0.5 * smooth(0.35, 0.7, t));

			// 틈에서 양옆으로 뿜는 불길 — 혓바닥마다 길이가 다르고, 폭 끝까지 뻗은 뒤 안쪽부터 꺼진다
			for (let x = 3; x < end; x++) {
				const u = (t - (x / L) * OPEN) / 0.26;
				if (u <= 0 || u >= 1) continue;
				for (const side of [-1, 1]) {
					const tongue = tongues[side > 0 ? 1 : 0][x], out = h * tongue * ease.outCubic(clamp(u * 1.6));
					const inner = out * smooth(0.3, 1, u);
					for (let d = inner; d < out; d++) {
						const v = d / h; // 0 틈 → 1 폭 끝
						const yy = mid[x] * (1 - v) + side * d;
						if (yy < -h || yy > h) break;
						p.dot(x + v * 5, yy, C[clamp(Math.round(n - 1 - u * 3.5 - (d / out) * 2.6), 1, n - 1)], 1);
					}
				}
			}
			for (const b of bursts) {
				const u = (t - b.at) / 0.24;
				if (u > 0 && u < 1) p.glow(b.x, b.y, h, C[n - 3], 0.35 * (1 - u));
			}

			// 가지 균열
			for (const f of forks) {
				if (f.x > end) continue;
				const g = clamp((t - (f.x / L) * OPEN) / 0.1) * (f.pts.length - 1);
				for (let i = 0; i < g; i++) {
					const k = Math.min(1, g - i), [ax, ay] = f.pts[i], [bx, by] = f.pts[i + 1];
					const c = C[clamp(Math.round((n - 2) * (1 - cool) - i * 0.5), 0, n - 1)];
					p.line(ax, ay + 1, ax + (bx - ax) * k, ay + (by - ay) * k + 1, () => C[0], fade * 0.8);
					p.line(ax, ay, ax + (bx - ax) * k, ay + (by - ay) * k, () => c, fade);
				}
			}

			// 가운데 균열 — 어두운 테두리 속에 달궈진 틈
			for (let x = 2; x < end; x++) {
				const taper = Math.min(1, x / 14, (L - x) / 20), w = (3 + 2.2 * Math.sin(x * 0.37) + 1.5 * Math.sin(x * 0.9)) * gape * taper + 0.6;
				for (let d = -w - 1; d <= w + 1; d += 1) {
					const e = Math.abs(d) / w;
					const c = e > 1 ? C[0] : C[clamp(Math.round((n - 1) * (1 - cool * 0.85) - e * 2.4), 0, n - 1)];
					p.dot(x, mid[x] + d, c, fade);
				}
			}

			if (t < 0.3) p.glowLine(4, 0, Math.max(6, end), 0, h * 0.5, C[n - 4], 0.3 * (1 - t / 0.3));
			if (t < 0.08) flash(p, 8, 0, h * 0.5 * (1 - t / 0.08) + 3, WHITE, C[n - 3], 0.4);
			rocks.draw(p);
			embers.draw(p);
		},
	};
}
