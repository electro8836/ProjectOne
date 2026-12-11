using UnityEngine;
using ProjectOne.Skill;

namespace ProjectOne.Unit.AI
{
	// 보스 — 페이즈 스킬세트 구동.
	//
	// BT 를 쓰지 않는다. 원하는 동작이 "매 틱 우선순위 재평가"(BT 의 강점)가 아니라
	// "페이즈마다 스킬세트가 바뀌고 HP 조건에서 관문(전멸기)을 거는" 상태 진행이기 때문이다.
	//
	// 역할 분담
	//   BossPhaseRunner — 페이즈 판정, 전환 시퀀스(무적·전멸기·기믹), 현재 스킬세트 제공
	//   여기            — 이동/조준과 차례 행동 시전(SkillSelector.TryCastExact, 순서는 러너가 보관)
	//
	// 스킬 ID 를 코드에 박지 않는다 — 세트도 관문도 전부 테이블이다 (설계 3장).
	public sealed class BossBehavior : IAiBehavior, IAiSpawnReset
	{
		private const float DecisionInterval = 0.2f;
		private const float FallbackRange = 2f;

		private readonly BossPhaseRunner _runner = new BossPhaseRunner();

		private float _decisionAccum = Random.Range(0f, DecisionInterval);
		private float _cachedRange = -1f;

		public void Tick(UnitBase self, Blackboard bb, float dt)
		{
			// 필드보스 구역 — 히어로가 구역 밖이면 타겟을 잡지도 움직이지도 않는다.
			// 싸운 흔적이 남은 보스는 필드 스포너가 회수해 새로 스폰한다(선공 보스가 밖의 히어로를 잡아 재스폰을 반복하지 않게 여기서 멈춘다).
			// 보스는 리쉬(자리 이탈 복귀)를 하지 않는다 — 구역이 그 역할을 한다.
			Monster monster = self as Monster;
			if (monster != null && monster.BossArea != null && monster.IsHeroInBossArea() == false)
			{
				self.Mover.Stop();
				return;
			}

			// 스킬/평타 모션 · 패턴(코드 스킬)이 도는 동안은 그 자리에서 마친다 — 이동도 판단도 하지 않는다
			SkillContainer sc = self.SkillContainer;
			if (sc != null && (sc.IsInAction == true || sc.IsRunningBehavior == true))
			{
				self.Mover.Stop();
				return;
			}

			// 페이즈 전환(무적 + 전멸기 캐스팅) 중에는 그 자리에 선다.
			// 캐스팅이 BlockMove 를 이미 걸지만, AI 가 조향을 시도하지 않게 명시적으로 멈춘다.
			if (_runner.Tick(self) == true)
			{
				self.Mover.Stop();
				return;
			}

			// 타겟 탐색만 주기적으로 — 이동은 매 프레임이라 반응성은 유지된다.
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

			// 사거리 밖이면 접근 — 겹침은 분리 벡터로 푼다.
			// 순서 행동 중이면 지금 차례 스킬의 사거리까지 붙는다(평타 차례면 평타 사거리).
			Vector2 toTarget = target.CachedPos - self.CachedPos;
			float stopDist = Mathf.Max(getActionRange(self), self.Radius + target.Radius);
			if (toTarget.sqrMagnitude > stopDist * stopDist)
			{
				self.Mover.SetFacing(toTarget);
				self.Mover.Move(toTarget + self.CachedSeparation, self.MoveSpeed);
				return;
			}

			// 사거리 안 — 응시하고 현재 페이즈 순서의 차례 행동을 쓴다.
			self.Mover.Stop();
			self.Mover.SetFacing(toTarget);

			if (_runner.HasPhases == true)
			{
				tickSequence(self);
				return;
			}

			// 페이즈 데이터가 없는 보스 — 보유 스킬 전체로 기존 규칙을 따른다.
			SkillSelector.Select(self, false);
		}

		// 스폰 리셋 — 풀에서 다시 꺼내 쓸 때 페이즈를 1부터 되돌리고, 이전 판에 깔아 둔 예고 장판을 걷는다.
		public void OnSpawnReset(UnitBase self)
		{
			BossTelegraphField.CancelAll(self);
			_runner.ResetForSpawn(self);
		}

		// 차례 행동을 시도한다. 시전했으면 다음 차례로 넘기고, 쿨다운이면 기다린다.
		// 영영 쓸 수 없는 스킬은 경고 후 건너뛴다 — 순서가 거기서 멈추면 보스가 아무것도 못 한다.
		private void tickSequence(UnitBase self)
		{
			EDT.Skill action = _runner.CurrentAction;
			if (action == EDT.Skill.None)
			{
				return;
			}

			bool invalid;
			if (SkillSelector.TryCastExact(self, action, out invalid) == true)
			{
				_runner.AdvanceAction();
				return;
			}

			if (invalid == true)
			{
				Debug.LogWarning($"[BossBehavior] 순서 행동 {action} 을(를) 시전할 수 없어 건너뜁니다 — 몬스터 {self.GetTableID()} 의 보유 세트·CastingType 을 확인하세요.");
				_runner.AdvanceAction();
			}
		}

		// 순서 행동 중이면 차례 스킬의 사거리, 아니면 보유 스킬의 최소 사거리.
		private float getActionRange(UnitBase self)
		{
			if (_runner.HasPhases == true)
			{
				float range = SkillSelector.GetRange(self, _runner.CurrentAction);
				if (range > 0f)
				{
					return range;
				}
			}

			return getRange(self);
		}

		// 정지 거리는 보유 스킬의 최소 사거리다. 불변이라 최초 1회만 조회한다.
		private float getRange(UnitBase self)
		{
			if (_cachedRange < 0f)
			{
				float min = (self.SkillContainer != null) ? self.SkillContainer.GetMinSkillRange() : -1f;
				_cachedRange = (min > 0f) ? min : FallbackRange;
			}

			return _cachedRange;
		}
	}
}
