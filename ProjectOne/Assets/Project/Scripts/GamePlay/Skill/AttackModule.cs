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
		public float splashRadius;	// 충격파 — 적중한 적 주변 반경
		public int repeat;			// 연사 — 같은 공격을 짧은 간격으로 반복하는 횟수
		public int echo;			// 메아리 — 늦게 약하게 반복하는 횟수
		public int extraHit;		// 연타 — 적중당 추가 타격 수
		public int backShot;		// 사방 발사 — 뒤(1) · 양옆(2·3) 방향 추가
		public int split;			// 분열 — 갈라지는 갈래 수
		public float homing;		// 유도 — 선회 각(도/초)
		public int returnCount;		// 부메랑 — 돌아오는 횟수
		public float pull;			// 흡인 — 끌어당기는 거리
		public float chill;			// 냉각 — 둔화 부여 확률
		public float wave;			// 검기 — 공격력 대비 검기 피해 배율 (0 이면 검기 없음)

		// 대가가 깎을 수 있는 피해의 하한 — 피해 배율 합이 이 아래로 내려가지 않는다 (12.5)
		private const float MIN_DAMAGE_SCALE = 0.2f;
		private const float MIN_SPEED_SCALE = 0.2f;

		public bool IsEmpty
		{
			get
			{
				return sizeRate == 0f && count == 0 && pierce == 0 && bounce == 0 && rangeRate == 0f && damageRate == 0f && speedRate == 0f
					&& splashRadius == 0f && repeat == 0 && echo == 0 && extraHit == 0 && backShot == 0 && split == 0 && homing == 0f
					&& returnCount == 0 && pull == 0f && chill == 0f && wave == 0f;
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

		public float SpeedScale
		{
			get { return (1f + speedRate < MIN_SPEED_SCALE) ? MIN_SPEED_SCALE : 1f + speedRate; }
		}

		public float RangeScale
		{
			get { return 1f + rangeRate; }
		}

		// 사방 발사 방향(도) — 0 = 원래 방향, 1 = 뒤, 2·3 = 양옆
		public static float BackShotAngle(int index)
		{
			switch (index)
			{
				case 1:		return 180f;
				case 2:		return SkillConstants.BACKSHOT_SIDE_ANGLE;
				case 3:		return -SkillConstants.BACKSHOT_SIDE_ANGLE;
			}

			return 0f;
		}

		// 사방 발사로 늘어난 방향 수 (원래 방향 포함, 최대 4)
		public int DirectionCount
		{
			get { return 1 + ((backShot > 3) ? 3 : backShot); }
		}

		// 각인 보너스 — 이득(양수)에 gain, 대가(음수)에 cost 를 곱한다 (13.2). 개수로 세는 값은 바꾸지 않는다.
		public void Scale(float gain, float cost)
		{
			sizeRate *= (sizeRate > 0f) ? gain : cost;
			rangeRate *= (rangeRate > 0f) ? gain : cost;
			damageRate *= (damageRate > 0f) ? gain : cost;
			speedRate *= (speedRate > 0f) ? gain : cost;
			splashRadius *= gain;
			homing *= gain;
			pull *= gain;
			chill *= gain;
			wave *= gain;
		}

		public void Add(in AttackModule other)
		{
			sizeRate += other.sizeRate;
			count += other.count;
			pierce += other.pierce;
			bounce += other.bounce;
			rangeRate += other.rangeRate;
			damageRate += other.damageRate;
			speedRate += other.speedRate;
			splashRadius += other.splashRadius;
			repeat += other.repeat;
			echo += other.echo;
			extraHit += other.extraHit;
			backShot += other.backShot;
			split += other.split;
			homing += other.homing;
			returnCount += other.returnCount;
			pull += other.pull;
			chill += other.chill;
			wave += other.wave;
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
				case EDT.ModuleEffectType.SplashRadius:
					splashRadius += value;
					break;
				case EDT.ModuleEffectType.Repeat:
					repeat += (int)value;
					break;
				case EDT.ModuleEffectType.Echo:
					echo += (int)value;
					break;
				case EDT.ModuleEffectType.ExtraHit:
					extraHit += (int)value;
					break;
				case EDT.ModuleEffectType.BackShot:
					backShot += (int)value;
					break;
				case EDT.ModuleEffectType.Split:
					split += (int)value;
					break;
				case EDT.ModuleEffectType.Homing:
					homing += value;
					break;
				case EDT.ModuleEffectType.Return:
					returnCount += (int)value;
					break;
				case EDT.ModuleEffectType.Pull:
					pull += value;
					break;
				case EDT.ModuleEffectType.Chill:
					chill += value;
					break;
				case EDT.ModuleEffectType.Wave:
					wave += value;
					break;
			}
		}
	}
}
