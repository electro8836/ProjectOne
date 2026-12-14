using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using EDT;
using ProjectOne.Audio;
using ProjectOne.Avatar;
using ProjectOne.Data;
using ProjectOne.Resources;
using ProjectOne.Settings;
using ProjectOne.UI;
using ProjectOne.Consumables;
using ProjectOne.Costumes;
using ProjectOne.DailyBonuses;
using ProjectOne.HeroPasses;
using ProjectOne.Items;
using ProjectOne.Localizing;
using ProjectOne.Pets;
using ProjectOne.Monsters;
using ProjectOne.Quests;
using ProjectOne.Reward;
using ProjectOne.Shop;
using ProjectOne.Skill;
using ProjectOne.SkillBooks;
using ProjectOne.Unit.Stats;

namespace ProjectOne.Flow
{
	// 부트 상태 — 정적 테이블/SFX 로드 등 초기화.
	// 기존 GameBootstrapper.bootAsync 시퀀스를 그대로 옮겨왔다.
	// 1.Bootstrap 씬은 이미 로드된 상태이므로 씬 로드는 하지 않는다.
	public class BootState : IGameState
	{
		public async UniTask EnterAsync(CancellationToken ct)
		{
			// 0) 로컬 설정 로드 (가벼움, 타이틀 전 적용)
			SettingsManager.Instance.Load();
			SettingsManager.Instance.ApplyFrameRate();

			// 1) 정적 테이블 일괄 로드 (Addressables 라벨	 "Tables" → 자동생성 EDT.Loader)
			var (cancelled, ok) = await TableBootLoader.LoadAllAsync(ct).SuppressCancellationThrow();
			if (cancelled)
			{
				return;
			}
			if (ok == false)
			{
				return;
			}

			// 1-0) 문구를 설정된 언어로 바꾼다 — 카탈로그가 테이블 문구를 들고 가기 전이어야 한다
			Loc.Apply(SettingsManager.Instance.Language);

			// 1-1) 정적 조회 인덱스 구축 — 반드시 테이블 로드 이후여야 한다(둘 다 테이블에서 만든다).
			StatCatalog.Build();
			SkillParamCatalog.Build();
			OptionCatalog.Build();
			BattlePowerCalculator.Build();	// StatCatalog · OptionCatalog 이후여야 한다 — 둘을 모두 참조한다
			EquipmentCatalog.Build();
			WeaponCatalog.Build();
			SkillModifierCatalog.Build();
			CommonSkillCatalog.Build();	// SkillModifierCatalog 이후여야 한다 — 레벨·승급 모디파이어의 대상을 검증한다
			MonsterCatalog.Build();
			CostumeCatalog.Build();
			PetCatalog.Build();
			RewardCatalog.Build();
			DailyBonusCatalog.Build();	// RewardCatalog 이후여야 한다 — 출석 보상 그룹의 존재를 검증한다
			HeroPassCatalog.Build();
			ConsumableCatalog.Build();
			QuestCatalog.Build();	// RewardCatalog 이후여야 한다 — 상자의 보상 그룹 존재를 검증한다
			ShopCatalog.Build();

			// 2) FMOD 뱅크 로드 대기 + 샘플 데이터 선로드 — 첫 재생 끊김 방지
			cancelled = await AudioManager.Instance.WaitForBanksAsync(ct).SuppressCancellationThrow();
			if (cancelled)
			{
				return;
			}

			// 2-1) 무기별 애니메이터 오버라이드 프리로드 — 무기 교체 경로가 동기라 미리 잡아 둔다
			cancelled = await WeaponCatalog.PreloadAnimControllersAsync(ct).SuppressCancellationThrow();
			if (cancelled)
			{
				return;
			}

			// 2-2) 바디 코스튬(파츠 세트) 프리로드 — 장비 교체 경로가 동기라 미리 잡아 둔다
			cancelled = await AvatarCatalog.PreloadAsync(ct).SuppressCancellationThrow();
			if (cancelled)
			{
				return;
			}

			// 3) 아웃게임 UI 아이콘 아틀라스 로드 (AtlasManifest 주입 목록) — 화면 열 때 슬롯/아이콘 즉시 표시
			AtlasManifest atlasManifest = AssetBundleLoader.Instance.AtlasManifest;
			if (atlasManifest != null && atlasManifest.AtlasAddresses.Count > 0)
			{
				cancelled = await AtlasManager.Instance.LoadAsync(atlasManifest.AtlasAddresses, ct).SuppressCancellationThrow();
				if (cancelled)
				{
					return;
				}
			}
			else
			{
				Debug.LogWarning("[BootState] AtlasManifest 미연결 또는 비어 있음. 아틀라스 로드 건너뜀. (부트 씬 AssetBundleLoader에 AtlasManifest 연결 + Mark All 실행 필요)");
			}

			Debug.Log("부트 완료 — Stat:" + Table_Stat.All().Count
				+ " StatDetail:" + Table_StatDetail.All().Count
				+ " Skill:" + Table_Skill.All().Count
				+ " Item:" + Table_Item.All().Count
				+ " Monster:" + Table_Monster.All().Count);

			// 다음 상태로 자동 전이
			GameFlow.Instance.ChangeStateAsync(new TitleState()).Forget();
		}

		public UniTask ExitAsync()
		{
			return UniTask.CompletedTask;
		}
	}
}
