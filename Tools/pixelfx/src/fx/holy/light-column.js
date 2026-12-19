// ProjectOne 추가 이펙트 — 대상 위로 떨어지는 짧은 빛기둥 한 줄 (원점 = 기둥이 닿는 바닥 가운데)
import { clamp, ease, fit, Rng, WHITE } from "../../core/index.js";

export const meta = {
  name: "Light column",
  desc: "A narrow shaft of light slams down onto the mark: a white-hot core flashes, a ring of light splashes over the floor, motes rise, then the shaft thins to a thread and is gone.",
  tags: ["holy", "pillar", "light", "strike", "ground", "one-shot"],
  size: [80, 168],
  origin: [40, 156],
  duration: 0.6,
  loop: false,
  fps: 30,
  bg: "ground",
  options: {
    palette: ["#2a1c08", "#9a6c18", "#d8a428", "#ffd84a", "#fff09a", "#fffbe6"],
    width: 10,
    seed: 5,
  },
};

const TOP = -150; // 기둥 꼭대기
const DROP = 0.06; // 빛이 바닥까지 내리꽂히는 시간
const FLASH = 0.12; // 흰 섬광이 끝나는 시점

export function create(o) {
  const C = fit(o.palette, 6), W = o.width, R = new Rng(o.seed);
  const motes = Array.from({ length: 10 }, () => ({ x: R.range(-W * 0.8, W * 0.8), v: R.range(60, 140), d: R.range(0.05, 0.2), c: R.int(3, 5) }));
  let t = 0;
  return {
    update(dt) {
      t += dt;
    },
    draw(p) {
      const head = TOP + (0 - TOP) * ease.outExpo(clamp(t / DROP));
      const thin = ease.inQuad(clamp((t - FLASH) / (meta.duration - FLASH)));
      const w = W * (1 - thin);
      if (w < 0.6) return;
      const flash = t < FLASH;
      // 바깥 빛 → 몸통 → 흰 심 순으로 좁아진다
      p.glowLine(0, TOP, 0, head, w * 0.9, C[2], (flash ? 0.45 : 0.25) * (1 - thin));
      p.beam(0, TOP, 0, head, w + 2, C[2], 0.7 * (1 - thin));
      p.beam(0, TOP, 0, head, w, C[3], 0.9 * (1 - thin));
      if (w > 2) p.beam(0, TOP, 0, head, Math.max(1, w * 0.45), flash ? WHITE : C[4], 1 - thin * 0.5);
      // 바닥에 닿은 뒤 빛 고리가 퍼진다
      if (t > DROP) {
        const u = clamp((t - DROP) / 0.35);
        const rx = W * 0.8 + W * 1.6 * ease.outQuart(u);
        p.ellipse(0, 0, rx, rx * 0.35, C[4], 0.7 * (1 - u));
        p.glow(0, 0, rx, C[3], 0.35 * (1 - u));
      }
      // 기둥 안에서 떠오르는 빛 알갱이
      for (const m of motes) {
        const tt = t - m.d;
        if (tt <= 0) continue;
        const y = -m.v * tt, a = clamp(1 - tt / 0.4);
        if (a <= 0 || y < TOP) continue;
        p.dot(m.x * (1 - thin), y, C[m.c], a);
      }
    },
  };
}
