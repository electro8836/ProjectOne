namespace ProjectOne.Skill
{
	// 공격 1종(평타 또는 장비 스킬)에 붙은 공용 스킬 모듈 값의 합 (스킬성장 설계 12장).
	//
	// 효과 종류마다 합으로 모은다 — 같은 분류끼리는 더하고, 다른 분류끼리는 공격에 적용될 때 곱해진다 (12.5).
	// 히어로의 SkillResolver 가 슬롯·무기가 바뀔 때만 다시 계산해 리졸브 사본에 실어 둔다.
	public struct AttackModule
	{
		public float sizeRate;		// 크기 배율 증가 — 최종 크기 = 1 + sizeRate
		public int count;			// 추가 갈래(투사체·광선) · 잔상 타격(타격)
		public int pierce;			// 투사체 추가 관통
		public int bounce;			// 투사체 추가 튕김 · 광선 꺾임
		public float rangeRate;		// 광선 사거리 배율 증가
		public float damageRate;	// 대가 — 피해 배율 증감 (음수). 크기·개수 모듈이 갖는다 (12.5)
		public float speedRate;		// 대가 — 투사체 탄속 배율 증감 (음수)

		// 대가가 깎을 수 있는 피해의 하한 — 피해 배율 합이 이 아래로 내려가지 않는다 (12.5)
		private const float MIN_DAMAGE_SCALE = 0.2f;
		private const float MIN_SPEED_SCALE = 0.2f;

		public bool IsEmpty
		{
			get { return sizeRate == 0f && count == 0 && pierce == 0 && bounce == 0 && rangeRate == 0f && damageRate == 0f && speedRate == 0f; }
		}

		public float SizeScale
		{
			get { return 1f + sizeRate; }
		}

		public float DamageScale
		{
			get { return (1f + damageRate < MIN_DAMAGE_SCALE) ? MIN_DAMAGE_SCALE : 1f + damageRate; }
		}

		public float SpeedScale
		{
			get { return (1f + speedRate < MIN_SPEED_SCALE) ? MIN_SPEED_SCALE : 1f + speedRate; }
		}

		public void Add(EDT.ModuleEffectType type, float value)
		{
			switch (type)
			{
				case EDT.ModuleEffectType.SizeRate:
					sizeRate += value;
					break;
				case EDT.ModuleEffectType.Count:
					count += (int)value;
					break;
				case EDT.ModuleEffectType.Pierce:
					pierce += (int)value;
					break;
				case EDT.ModuleEffectType.Bounce:
					bounce += (int)value;
					break;
				case EDT.ModuleEffectType.RangeRate:
					rangeRate += value;
					break;
				case EDT.ModuleEffectType.DamageRate:
					damageRate += value;
					break;
				case EDT.ModuleEffectType.SpeedRate:
					speedRate += value;
					break;
			}
		}
	}
}
