namespace ProjectOne.Skill
{
	// 공격 1종(평타 또는 특수기)에 붙은 룬 모듈 값의 합 (스킬성장 설계 12장).
	//
	// 효과 종류마다 합으로 모은다 — 같은 분류끼리는 더하고, 다른 분류끼리는 공격에 적용될 때 곱해진다 (12.5).
	// 히어로의 SkillResolver 가 슬롯·무기가 바뀔 때만 다시 계산해 리졸브 사본에 실어 둔다.
	public struct AttackModule
	{
		public float sizeRate;		// 크기 배율 증가 — 최종 크기 = 1 + sizeRate
		public int count;			// 추가 갈래(투사체·광선) · 잔상 타격(타격)
		public int pierce;			// 투사체 추가 관통
		public float damageRate;	// 대가 — 피해 배율 증감 (음수). 크기·개수 모듈이 갖는다 (12.5)
		public int echo;			// 메아리 — 늦게 약하게 반복하는 횟수
		public int returnCount;		// 부메랑 — 돌아오는 횟수
		public float wave;			// 검기 — 공격력 대비 검기 피해 배율 (0 이면 검기 없음)

		// 10성 각성 (빌드 지침 7.2)
		public float pierceDamage;	// 꿰뚫는 촉 — 관통한 적 수 × 이 값만큼 피해 증가
		public float returnDamage;	// 되돌이 날 — 돌아오는 적중의 피해 증가
		public int wavePierce;		// 검기의 날 — 검기 투사체 추가 관통
		public float echoDamage;	// 메아리 종 — 메아리 피해 배율 증가
		public float echoSpread;	// 공명석 — 메아리가 맞은 적 주변 이 반경으로 퍼진다

		// 대가가 깎을 수 있는 피해의 하한 — 피해 배율 합이 이 아래로 내려가지 않는다 (12.5)
		private const float MIN_DAMAGE_SCALE = 0.2f;

		public bool IsEmpty
		{
			get
			{
				return sizeRate == 0f && count == 0 && pierce == 0 && damageRate == 0f && echo == 0 && returnCount == 0 && wave == 0f
					&& pierceDamage == 0f && returnDamage == 0f && wavePierce == 0 && echoDamage == 0f && echoSpread == 0f;
			}
		}

		public float SizeScale
		{
			get { return 1f + sizeRate; }
		}

		public float DamageScale
		{
			get { return (1f + damageRate < MIN_DAMAGE_SCALE) ? MIN_DAMAGE_SCALE : 1f + damageRate; }
		}

		// 메아리 한 번의 피해 배율
		public float EchoRate
		{
			get { return SkillConstants.ECHO_DAMAGE_RATE + echoDamage; }
		}

		public void Add(in AttackModule other)
		{
			sizeRate += other.sizeRate;
			count += other.count;
			pierce += other.pierce;
			damageRate += other.damageRate;
			echo += other.echo;
			returnCount += other.returnCount;
			wave += other.wave;
			pierceDamage += other.pierceDamage;
			returnDamage += other.returnDamage;
			wavePierce += other.wavePierce;
			echoDamage += other.echoDamage;
			echoSpread += other.echoSpread;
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
				case EDT.ModuleEffectType.DamageRate:
					damageRate += value;
					break;
				case EDT.ModuleEffectType.Echo:
					echo += (int)value;
					break;
				case EDT.ModuleEffectType.Return:
					returnCount += (int)value;
					break;
				case EDT.ModuleEffectType.Wave:
					wave += value;
					break;
				case EDT.ModuleEffectType.PierceDamage:
					pierceDamage += value;
					break;
				case EDT.ModuleEffectType.ReturnDamage:
					returnDamage += value;
					break;
				case EDT.ModuleEffectType.WavePierce:
					wavePierce += (int)value;
					break;
				case EDT.ModuleEffectType.EchoDamage:
					echoDamage += value;
					break;
				case EDT.ModuleEffectType.EchoSpread:
					echoSpread += value;
					break;
			}
		}
	}
}
