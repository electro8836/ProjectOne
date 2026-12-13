using UnityEngine;
using EDT;
using ProjectOne.Unit;

namespace ProjectOne.Projectile
{
	// 발사체 1발의 발사 파라미터 — 스킬 효과 시스템과 연동(적중 시 hitEffect 적용).
	// 속도/수명/이동 방식은 발사체 프리팹(Projectile 컴포넌트)이 소유한다 — 여기엔 발사 순간 정보만 담는다.
	public struct ProjectileData
	{
		public Vector3 direction;     // 발사 방향(정규화)
		public Vector3 startPos;      // 발사 시작 위치(월드)

		public UnitBase caster;       // 발사자 — faction 판정·효과 귀속
		public EDT.Skill skillId;         // 발동 스킬 — 효과 귀속
		public SkillEffect hitEffect; // 적중 시 적용할 효과
		public UnitBase target;       // 유도 궤적용 타겟 (직선이면 미사용)
		public float hitRadius;       // 임팩트 AoE 반경 (0=단일 타겟, >0=원형 범위 적용)
		public float speedRate;       // 프리팹 속도에 곱할 배율 (0 이하면 1로 취급)
		public int pierce;            // 추가 관통 수. 총 적중 = pierce + 1 (0=첫 적중에 소멸)
		public int bounce;            // 튕김 수 — 적중 후 가까운 다음 적으로 다시 날아간다 (0=튕기지 않음)
		public float sizeScale;       // 크기 배율 — 공용 스킬 거대화 (0 이하면 1로 취급)
		public float rangeScale;      // 수명·사거리 배율 — 공용 스킬 장거리 (0 이하면 1로 취급)
		public float damageScale;     // 적중 피해 배율 — 분열 갈래·메아리 (0 이하면 1로 취급)
		public float homing;          // 유도 선회 각(도/초) — 0 이면 유도하지 않는다
		public int split;             // 첫 적중 때 갈라지는 갈래 수
		public int returnCount;       // 사라질 때 시전자에게 돌아오는 횟수 (부메랑)
		public bool followUp;         // 후속 적중 — 온히트·평타 적중 통지를 일으키지 않는다 (분열 갈래·검기)
		public UnitBase ignoreUnit;   // 처음부터 맞히지 않을 대상 — 분열 갈래가 갈라져 나온 적
		public int swingId;           // 이 발을 낸 공격의 번호 — 한 공격의 여러 발이 맞아도 평타 1타로 센다 (0=발마다 센다)
		public string prefabPath;     // 이 발사체의 프리팹 주소 — 분열 갈래를 같은 모양으로 낸다

		public string expireVFX;      // 소멸(수명/사거리 만료) 시 출력 VFX 주소 (없으면 빈 문자열)
		public string expireSFX;      // 소멸(수명/사거리 만료) 시 출력 SFX 주소 (없으면 빈 문자열)
	}
}
