// 마력탄 — 제자리에서 도는 투사체용 루프. 원점 = 구슬 중심, 오른쪽으로 날아가며 왼쪽에 꼬리를 남긴다.
import { fit, WHITE, TAU } from "../../core/index.js";
import { beat } from "./_lib.js";

export const meta = {
  name: "Mana orb",
  desc: "A small arcane orb in flight for a projectile sprite: a white-hot heart, two sparks circling it and a short twisting ribbon trailing behind. The origin is the centre of the orb.",
  tags: ["projectile", "magic", "arcane", "orb", "directional", "loop"],
  size: [40, 20],
  origin: [30, 10],
  duration: 0.4,
  loop: true,
  fps: 30,
  bg: "ground",
  options: { palette: ["#2b1252", "#6b2cc0", "#9a48ec", "#c684ff", "#ecc8ff"], radius: 3, tail: 20, seed: 4 },
};

export function draw(p, t, o) {
  const C = fit(o.palette, 5), R = o.radius, L = o.tail, D = meta.duration, ph = t / D;

  // 꼬리 — 뒤로 갈수록 가늘어지는 띠가 물결친다
  for (let x = 0; x <= L; x += 0.5) {
    const k = 1 - x / L, y = Math.sin(x * 0.45 - ph * TAU) * 2 * (1 - k), w = R * 0.75 * k;
    for (let s = -w; s <= w; s += 0.5) p.dot(-x, y + s, k > 0.7 ? C[3] : k > 0.35 ? C[2] : C[1], Math.min(1, k * 1.6));
  }
  // 뒤로 흩어지는 알갱이
  beat(t, D, 5, o.seed, (r) => r.range(0.16, 0.28), (age, life, r) => {
    const k = age / life;
    p.px(Math.round(-3 - k * r.range(10, 20)), Math.round(r.range(-4, 4) * (0.4 + k)), k < 0.5 ? C[4] : C[2]);
  });
  // 구슬
  p.circle(0, 0, R + 1, C[1]);
  p.circle(0, 0, R, C[3]);
  p.circle(0.4, -0.4, R * 0.55, WHITE);
  for (let i = 0; i < 2; i++) {
    const a = ph * TAU + (i * TAU) / 2;
    p.px(Math.round(Math.cos(a) * (R + 2)), Math.round(Math.sin(a) * (R + 2) * 0.7), i ? C[4] : WHITE);
  }
}
