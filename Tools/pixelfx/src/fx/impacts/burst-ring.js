// ProjectOne 추가 이펙트 — 원형 폭발 — 시전자(또는 지점) 중심에서 충격파가 반지름 radius 까지 퍼진다. 탑다운·중력 없음.
// style: burst(충격파 + 파편) / quake(바닥 균열이 남는다) / pulse(옅은 고리만 — 장판 틱) / charge(안쪽으로 모여든다)
import { clamp, ease, fit, Rng, TAU, WHITE } from "../../core/index.js";
import { Streaks, flash, dottedRing } from "../melee/_p1.js";

export const meta = {
	name: "Burst ring",
	desc: "Seen from above, a shockwave fills a circle of exact radius: a burst with flung sparks, a quake that leaves cooling cracks, a faint pulse, or an inward charge.",
	tags: ["shockwave", "explosion", "aoe", "circle", "skill", "one-shot"],
	size: [192, 192],
	origin: [96, 96],
	duration: 0.8,
	loop: false,
	fps: 30,
	bg: "dark",
	options: {
		palette: ["#1f0b10", "#8c1d1c", "#cc3a1a", "#f2701f", "#ffae35", "#ffe27a", "#fff8d6", "#ffffff"],
		radius: 84,
		style: "burst",
		seed: 4,
	},
};

const GROW = 0.2;	// 충격파가 범위 끝에 닿는 시간

export function create(o) {
	const C = fit(o.palette, 8), n = C.length, Rg = new Rng(o.seed), R = o.radius, st = o.style;
	const sparks = new Streaks(C.slice(2)), charge = st === "charge", pulse = st === "pulse", quake = st === "quake";

	// 중심에서 뻗는 균열 — 꺾인 선분 묶음
	const cracks = [];
	if (quake) {
		const count = 9;
		for (let i = 0; i < count; i++) {
			let g = (i / count) * TAU + Rg.range(-0.2, 0.2), r = R * 0.08;
			const pts = [[Math.cos(g) * r, Math.sin(g) * r]], end = R * Rg.range(0.75, 0.98);
			while (r < end) {
				r = Math.min(end, r + R * Rg.range(0.1, 0.18));
				g += Rg.range(-0.14, 0.14);
				pts.push([Math.cos(g) * r, Math.sin(g) * r]);
			}
			cracks.push(pts);
		}
	}

	if (charge) {
		// 바깥에서 중심으로 빨려든다
		for (let i = 0; i < 46; i++) {
			const g = Rg.range(0, TAU), r = R * Rg.range(0.65, 1), life = Rg.range(0.22, 0.34), sp = (r * 0.9) / life;
			sparks.add(Math.cos(g) * r, Math.sin(g) * r, -Math.cos(g) * sp, -Math.sin(g) * sp, life, 8, 0, Rg.range(0, 0.46));
		}
	} else if (!pulse) {
		for (let i = 0; i < Math.round(R * 0.4); i++) {
			const g = Rg.range(0, TAU), r = R * Rg.range(0.1, 0.35), sp = R * Rg.range(3.5, 7);
			sparks.add(Math.cos(g) * r, Math.sin(g) * r, Math.cos(g) * sp, Math.sin(g) * sp, Rg.range(0.2, 0.42), 8, 6, Rg.range(0, 0.04));
		}
	}

	let t = 0;
	return {
		update(dt) {
			t += dt;
			sparks.update(dt);
		},
		draw(p) {
			if (charge) {
				// 줄어드는 고리 셋 + 중심에 뭉치는 빛, 마지막에 번쩍
				for (let k = 0; k < 3; k++) {
					const u = clamp((t - k * 0.18) / 0.4);
					if (u <= 0 || u >= 1) continue;
					const r = R * (1 - ease.inQuad(u));
					p.ring(0, 0, r, 1 + u * 2, C[2 + Math.round(u * 4)], 0.35 + 0.6 * u);
				}
				const f = clamp(t / 0.72);
				p.glow(0, 0, 10 + R * 0.4 * f, C[n - 4], 0.45 * f * (t > 0.72 ? 0 : 1));
				sparks.draw(p);
				if (t > 0.62) flash(p, 0, 0, 16 * (1 - Math.abs(t - 0.7) / 0.1), WHITE, C[n - 2], 0.5);
				return;
			}

			const u = clamp(t / GROW), r = R * ease.outCubic(u), fade = clamp(1 - (t - GROW) / 0.18);
			if (pulse) {
				const a = u < 1 ? 1 : fade;
				p.glow(0, 0, R * 0.9, C[n - 4], 0.16 * a);
				dottedRing(p, 0, 0, R - 1, C[n - 4], 0.8 * a, 0.3, 3);
				p.ring(0, 0, r, 2, C[n - 3], 0.9 * a);
				return;
			}

			// 바닥 균열 — 충격파를 따라 열렸다가 식는다
			for (const pts of cracks) {
				const cool = clamp((t - 0.15) / 0.6);
				const col = C[clamp(Math.round((n - 2) * (1 - cool)), 0, n - 1)], a = t > 0.6 ? 1 - (t - 0.6) / 0.2 : 1;
				for (let i = 1; i < pts.length; i++) {
					const [x0, y0] = pts[i - 1], [x1, y1] = pts[i];
					if (Math.hypot(x1, y1) > r) break;
					p.line(x0, y0 + 1, x1, y1 + 1, C[0], a * 0.8);
					if (i < pts.length * 0.6) p.line(x0 + 1, y0, x1 + 1, y1, col, a);
					p.line(x0, y0, x1, y1, col, a);
				}
			}

			if (t < GROW + 0.18) {
				const w = Math.max(1, R * 0.16 * (1 - u * 0.65) * fade);
				p.glow(0, 0, R * 0.95, C[n - 4], 0.42 * (u < 1 ? 1 - u * 0.4 : fade * 0.6));
				p.ring(0, 0, Math.max(2, r - w * 1.1), w * 0.8, C[2], 0.55 * fade);
				p.ring(0, 0, Math.max(2, r - w * 0.5), w * 0.7, C[n - 4], 0.9 * fade);
				p.ring(0, 0, r, Math.max(1, w * 0.4), u < 0.7 ? WHITE : C[n - 2], fade);
			}
			if (t < 0.14) flash(p, 0, 0, Math.min(26, R * 0.3) * (1 - t / 0.14), WHITE, C[n - 2], 0.7);
			if (t > GROW * 0.7) dottedRing(p, 0, 0, R - 0.5, C[n - 3], clamp(1 - (t - GROW) / 0.3), 0.2, 3);
			sparks.draw(p);
		},
	};
}
