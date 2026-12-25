// ProjectOne 추가 이펙트 — 버프가 붙은 동안 몸에서 피어오르는 오라 (반복형, 원점 = 시전자 몸 중앙)
// 몸을 가리지 않게 기운은 몸 양옆에 몰리고, 발밑에는 맥동하는 고리를 둔다. 색은 palette 로 정한다.
// 모든 움직임이 시각만의 함수라 마지막 프레임과 첫 프레임이 이어진다.
import { Rng, fit, smooth, TAU } from "../../core/index.js";

export const meta = {
	name: "Battle aura",
	desc: "A sustained buff: licks of colored energy rise along both sides of the body over a ring pulsing at the feet.",
	tags: ["buff", "aura", "power", "status", "loop"],
	size: [64, 80],
	origin: [32, 48],
	duration: 1,
	loop: true,
	fps: 20,
	bg: "dark",
	options: {
		palette: ["#3a0d12", "#8c1d1c", "#d8362a", "#ff7a4a", "#ffd0a0", "#ffffff"],
		width: 14,
		rise: 30,
		seed: 5,
	},
};

export function create(o) {
	const C = fit(o.palette, 6), R = new Rng(o.seed), W = o.width, H = o.rise, licks = [];
	for (let i = 0; i < 44; i++) {
		const side = i % 2 === 0 ? -1 : 1;
		licks.push({ x: side * W * R.range(0.55, 1.1), y: R.range(4, 13), ph: R.range(0, 1), len: R.range(7, 13), sway: R.range(0, TAU), h: H * R.range(0.65, 1.1) });
	}

	let t = 0;
	return {
		update(dt) {
			t += dt;
		},
		drawBack(p) {
			// 발밑 고리 — 한 바퀴에 두 번 맥동
			const k = 0.5 + 0.5 * Math.sin(t * TAU * 2);
			for (let i = 0; i < 48; i++) {
				const a = (i / 48) * TAU, r = W + 2 + k * 1.5;
				p.dot(Math.cos(a) * r, 13 + Math.sin(a) * r * 0.35, C[2], 0.9);
				p.dot(Math.cos(a) * (r - 2), 13 + Math.sin(a) * (r - 2) * 0.35, C[3], 0.35 + 0.4 * k);
			}
			p.glow(0, 0, 24, C[2], 0.22 + 0.08 * k);
		},
		draw(p) {
			for (const l of licks) {
				const u = (t + l.ph) % 1, a = smooth(0, 0.12, u) * (1 - smooth(0.65, 1, u));
				if (a <= 0) continue;
				const y = l.y - l.h * u, x = l.x * (1 - 0.35 * u) + Math.sin(l.sway + t * TAU) * 1.5;
				const len = Math.max(2, l.len * (1 - 0.5 * u));
				for (let j = 0; j < len; j++) {
					const q = j / len, wide = q < 0.45 && u < 0.55;
					const c = q < 0.25 ? C[4] : q < 0.6 ? C[3] : C[2];
					p.dot(x, y + j, c, a * (1 - q * 0.6));
					if (wide) p.dot(x + 1, y + j + 1, C[2], a * 0.8);
				}
			}
		},
	};
}
