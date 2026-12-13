// 번개 정령 — 제자리에서 떠 있는 작은 전기 도깨비불. 유닛 스프라이트로 쓰므로 원점이 몸 중앙이고 배경 빛이 없다.
import { fit, rng, TAU, WHITE, loopNoise } from "../../core/index.js";
import { VOLT, zigzag, crackle } from "./_lib.js";

export const meta = {
  name: "Storm spirit",
  desc: "A small hovering wisp of lightning with two dark eyes, a flickering crown and arcs spat off its skin.",
  tags: ["lightning", "electric", "spirit", "wisp", "summon", "loop"],
  size: [48, 56],
  origin: [24, 30],
  duration: 1.2,
  loop: true,
  fps: 15,
  bg: "none",
  options: { palette: VOLT, seed: 4 },
};

const FPS = 15, N = 18;

export function draw(p, t, o) {
  const C = fit(o.palette, 8), f = Math.floor(t * FPS + 1e-6) % N, r = rng(o.seed, 1, f), ph = f / N;
  const y = Math.round(1.6 * Math.sin(ph * TAU)), R = 8;
  // 꼬리 — 아래로 가늘어지며 흔들린다
  for (let i = 9; i >= 1; i--) {
    const u = i / 9, w = (R - 2) * (1 - u) + 0.6, sx = Math.sin(ph * TAU * 2 - u * 3) * 2.6 * u;
    p.circle(sx, y + 4 + u * 13, w + 1, C[1]);
  }
  for (let i = 9; i >= 1; i--) {
    const u = i / 9, w = (R - 2) * (1 - u) + 0.6, sx = Math.sin(ph * TAU * 2 - u * 3) * 2.6 * u;
    p.circle(sx, y + 4 + u * 13, w, u < 0.5 ? C[4] : C[3]);
  }
  // 정수리 불꽃 세 갈래
  for (let i = -1; i <= 1; i++) {
    const h = 6 + 2.5 * loopNoise(ph, 1.2, o.seed + i * 5) + (i ? 0 : 3), bx = i * 4.5;
    for (let k = 0; k <= h; k++) {
      const u = k / h;
      p.circle(bx + i * u * 2, y - R + 2 - k, 1.9 * (1 - u) + 0.4, u < 0.5 ? C[5] : C[4]);
    }
  }
  // 몸통
  p.circle(0, y, R + 1, C[1]);
  p.circle(0, y, R, C[4]);
  p.circle(-0.8, y - 0.8, R * 0.78, C[5]);
  p.circle(-1.4, y - 1.6, R * 0.5, C[6]);
  // 눈 — 한 번 깜빡인다
  for (const ex of [-3, 3]) {
    if (f === 12) p.line(ex - 1, y, ex, y, C[0]);
    else {
      p.circle(ex, y - 0.5, 1.5, C[0]);
      p.px(ex - 0.5, y - 1.5, WHITE);
    }
  }
  // 몸에서 튀는 전기 — 두 프레임마다 다시 친다
  const q = rng(o.seed, 9, f >> 1);
  for (let i = 0; i < 3; i++) {
    const a = q.range(0, TAU), l = q.range(6, 10), x0 = Math.cos(a) * (R + 1), y0 = y + Math.sin(a) * (R + 1), b = a + q.range(-0.6, 0.6);
    crackle(p, zigzag(q, x0, y0, x0 + Math.cos(b) * l, y0 + Math.sin(b) * l, 0.4, 0.3), r.range(0.5, 0.9), C, 0);
  }
}
