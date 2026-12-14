// 대박 드랍 빛기둥 — loot-beam 의 기둥·바닥 고리를 금색으로 쓰고, 떨어진 무기 대신 별빛을 놓은 1회 재생판.
import { fit, smooth, cycle, rand, scale, TAU, WHITE } from "../../core/index.js";
import { glint } from "./_lib.js";
import { drawBack as drawBeam } from "./loot-beam.js";

export const meta = {
  name: "Jackpot beam",
  desc: "A tall pillar of gold light that bursts up where a jackpot drop fell, with motes and a star at its foot, then scatters.",
  tags: ["pickup", "loot", "beam", "rarity", "drop", "one-shot"],
  size: [96, 176],
  origin: [48, 162],
  duration: 2.2,
  loop: false,
  fps: 24,
  bg: "ground",
  options: {
    palette: ["#241204", "#4a2506", "#84480c", "#c47c16", "#f0b42c", "#ffd866", "#fff0b4", "#ffffff"],
    seed: 4,
  },
};

export function drawBack(p, t, o) {
  // 첫 고리가 퍼지는 순간(위상 0.08)부터 시작한다.
  drawBeam(p, t + 0.19, o);
}

export function draw(p, t, o) {
  const C = fit(o.palette, 8), T = meta.duration;
  cycle(t, T, 34, o.seed, (g) => g.range(0.8, 1.8), (age, life, r) => {
    const side = r.sign(), x = side * r.range(2, 16) + Math.sin(age * r.range(2, 4) + r.range(0, TAU)) * 1.6;
    const y = -r.range(1, 10) - r.range(26, 60) * age, k = Math.min(1, age / 0.2, (life - age) / 0.4);
    if (k <= 0 || y < -150) return;
    p.dot(x, y, WHITE, k * 1.5);
    p.dot(x, y + 1, C[6], k);
    p.dot(x, y + 2, C[4], k * 0.6);
    p.glow(x + 0.5, y + 0.5, 4, C[5], 0.4 * k);
  });
  glint(p, 0, -7, 8 + 2 * Math.sin(t * 9), WHITE, 0.9);

  // 끝에서 흩어진다 — 시작은 아래에서 위로 솟는다.
  const out = 1 - smooth(1.5, T, t), rise = 170 * Math.min(1, t / 0.16) + 8, f = p.frame;
  for (let j = 0; j < f.h; j++) {
    const up = meta.origin[1] - j;
    for (let i = 0; i < f.w; i++) {
      const n = j * f.w + i;
      if (up > rise || rand(i, j, 11) > out) f.color[n] = 0;
      if (f.light[n] !== 0 && (up > rise || out < 1)) f.light[n] = up > rise ? 0 : scale(f.light[n], out);
    }
  }
}
