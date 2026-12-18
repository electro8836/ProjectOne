using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using EDT;
using UnityEngine;
using ProjectOne.Resources;

namespace ProjectOne.Items
{
	// 무기 행 검증 + 무기별 애니메이터 오버라이드 캐시 (스킬성장 설계 3장).
	//
	// 무기 행이 평타·특수기·근접/원거리·애니메이터를 갖는다. 무기 교체 경로(Loadout.reapplyHero)가 완전 동기라
	// 오버라이드 컨트롤러는 부트에서 미리 잡아 두고 동기로 꺼내 쓴다.
	public static class WeaponCatalog
	{
		private static readonly Dictionary<string, RuntimeAnimatorController> _animControllers =
			new Dictionary<string, RuntimeAnimatorController>();

		// 검증 1·2번 (설계 11장). 테이블 로드 직후 BootState 가 부른다.
		public static void Build()
		{
			Dictionary<int, Table_Equipment.Row>.Enumerator e = Table_Equipment.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_Equipment.Row row = e.Current.Value;
				if (row.WeaponType == WeaponType.None)
				{
					continue;
				}

				Table_Skill.Row normal = Table_Skill.Get(row.NormalAttackSkill);
				if (normal == null || normal.SkillCategory != SkillCategoryTypes.Normal)
				{
					Debug.LogError($"[WeaponCatalog] 무기 {row.ID} 의 기본공격이 없거나 Normal 분류가 아닙니다: {row.NormalAttackSkill}");
				}

				validateSpecial(row);

				if (row.RangeType == WeaponRangeType.None)
				{
					Debug.LogWarning($"[WeaponCatalog] 무기 {row.ID} 에 RangeType 이 없습니다 — 근접·원거리 피해 보너스가 적용되지 않습니다.");
				}

				if (row.WeaponShape == WeaponShape.None)
				{
					Debug.LogWarning($"[WeaponCatalog] 무기 {row.ID} 에 WeaponShape 이 없습니다 — 무기 코스튬이 표시되지 않습니다.");
				}

				if (string.IsNullOrEmpty(row.AnimControllerName) == true)
				{
					Debug.LogWarning($"[WeaponCatalog] 애니메이터 오버라이드가 없는 무기입니다: {row.ID}");
				}
			}
		}

		// 무기(Equipment)가 참조하는 AnimControllerName 을 전부 미리 로드한다.
		// 해제하지 않는다. 세션 내내 필요한 자산이고 여러 무기가 같은 주소를 공유해 종류가 적다.
		public static async UniTask PreloadAnimControllersAsync(CancellationToken ct = default(CancellationToken))
		{
			_animControllers.Clear();

			Dictionary<int, Table_Equipment.Row>.Enumerator e = Table_Equipment.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				string address = e.Current.Value.AnimControllerName;
				if (string.IsNullOrEmpty(address) == true || _animControllers.ContainsKey(address) == true)
				{
					continue;
				}

				// 구상 타입으로 요청한다 — Addressables 의 타입 필터가 베이스 타입에서 미스할 여지를 없앤다.
				AnimatorOverrideController controller = await ResourceManager.Instance.AcquireAsync<AnimatorOverrideController>(address, ct);
				if (controller == null)
				{
					// 조용히 넘기면 무기를 들어도 모션만 안 나오는 무음 실패가 된다.
					Debug.LogError($"[WeaponCatalog] 애니메이터 오버라이드 로드 실패 — address:{address}");
					continue;
				}

				_animControllers.Add(address, controller);
			}

			Debug.Log($"[WeaponCatalog] 애니메이터 오버라이드 프리로드 완료 — {_animControllers.Count}종");
		}

		// 프리로드된 오버라이드를 동기로 꺼낸다. 이름이 비어 있으면 null (무기 미착용 등 정상 경로).
		public static RuntimeAnimatorController GetAnimController(string address)
		{
			if (string.IsNullOrEmpty(address) == true)
			{
				return null;
			}

			RuntimeAnimatorController controller;
			if (_animControllers.TryGetValue(address, out controller) == false)
			{
				Debug.LogError($"[WeaponCatalog] 프리로드되지 않은 애니메이터 오버라이드 — address:{address}");
				return null;
			}

			return controller;
		}

		// 특수기 — 형태에 맞는 수치가 있는가 (지침 4.2). 일격형 · 소모형은 특수기가, 강화형은 특수기나 강화 평타 중 하나가 있어야 한다.
		private static void validateSpecial(Table_Equipment.Row row)
		{
			if (row.SpecialForm == SpecialForm.None)
			{
				Debug.LogError($"[WeaponCatalog] 무기 {row.ID} 에 특수기 형태가 없습니다.");
				return;
			}

			if (row.SpecialForm == SpecialForm.Empower)
			{
				if ((row.SpecialSkill == EDT.Skill.None && row.EmpowerAttack == EDT.Skill.None) || row.SpecialDuration <= 0f)
				{
					Debug.LogError($"[WeaponCatalog] 강화형 무기 {row.ID} 에 특수기 · 강화 평타 또는 강화 시간이 없습니다.");
				}
			}
			else if (Table_Skill.Get(row.SpecialSkill) == null)
			{
				Debug.LogError($"[WeaponCatalog] 무기 {row.ID} 의 특수기가 없습니다: {row.SpecialSkill}");
			}

			if (row.SpecialForm == SpecialForm.Consume && (row.SpecialTrigger == SpecialTrigger.None || row.SpecialChance <= 0f || row.SpecialCost <= 0f))
			{
				Debug.LogError($"[WeaponCatalog] 소모형 무기 {row.ID} 에 발동 조건 · 확률 · 소모량이 없습니다.");
			}

			if (row.SpecialForm != SpecialForm.Consume && row.StaminaGain <= 0f)
			{
				Debug.LogError($"[WeaponCatalog] 무기 {row.ID} 의 스태미나 회복량이 없습니다.");
			}
		}
	}
}
