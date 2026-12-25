using UnityEngine;
using ProjectOne.Skill;

namespace ProjectOne.Unit.AI
{
	// 승급 시험 기사 (작위 설계 3.3) — 히어로에게 붙어 평타를 치고, 마나가 가득 차면 바로 특수공격을 쓴다.
	// 특수공격의 순서와 마나는 Knight 가 가진다. 여기는 이동과 시전 시점만 정한다.
	public sealed class KnightBehavior : IAiBehavior, IAiSpawnReset
	{
		private const float DecisionInterval = 0.2f;

		// 평타 사거리보다 조금 안쪽에서 멈춘다 — 경계에 서면 히어로가 살짝 움직여도 평타가 끊긴다
		private const float StopRangeRatio = 0.85f;

		private float _decisionAccum = Random.Range(0f, DecisionInterval);

		public void Tick(UnitBase self, Blackboard bb, float dt)
		{
			// 평타 모션 · 특수공격이 도는 동안은 그 자리에서 마친다
			SkillContainer sc = self.SkillContainer;
			if (sc.IsInAction == true || sc.IsRunningBehavior == true)
			{
				self.Mover.Stop();
				return;
			}

			_decisionAccum += dt;
			if (_decisionAccum >= DecisionInterval)
			{
				_decisionAccum -= DecisionInterval;
				MonsterAiCommon.AcquireTarget(self, bb);
			}

			UnitBase target = bb.Target;
			if (target == null)
			{
				self.Mover.Stop();
				return;
			}

			Vector2 toTarget = target.CachedPos - self.CachedPos;
			Knight knight = self as Knight;
			if (knight != null && knight.IsManaFull == true)
			{
				self.Mover.Stop();
				self.Mover.SetFacing(toTarget);
				if (sc.TryCast(knight.NextSpecial) == true)
				{
					knight.OnSpecialUsed();
				}
				else if (sc.GetRuntime(knight.NextSpecial) == null)
				{
					Debug.LogWarning($"[KnightBehavior] 특수공격 {knight.NextSpecial} 이(가) 보유 스킬셋에 없어 건너뜁니다 — 기사 {self.GetTableID()} 의 MonsterSkillSet 을 확인하세요.");
					knight.OnSpecialUsed();
				}

				return;
			}

			EDT.Skill basic = sc.GetBasicAttack();
			float stopDist = Mathf.Max(SkillSelector.GetRange(self, basic) * StopRangeRatio, self.Radius + target.Radius);
			self.Mover.SetFacing(toTarget);
			if (toTarget.sqrMagnitude > stopDist * stopDist)
			{
				self.Mover.Move(toTarget + self.CachedSeparation, self.MoveSpeed);
				return;
			}

			self.Mover.Stop();
			bool invalid;
			SkillSelector.TryCastExact(self, basic, out invalid);
		}

		// 스폰 리셋 — 이전 판에 깔아 둔 예고 장판을 걷는다.
		public void OnSpawnReset(UnitBase self)
		{
			BossTelegraphField.CancelAll(self);
		}
	}
}
