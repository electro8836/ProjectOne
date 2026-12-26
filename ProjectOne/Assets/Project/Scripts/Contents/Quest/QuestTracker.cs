using EDT;
using ProjectOne.Event;
using ProjectOne.UserData;
using ProjectOne.Utils;

namespace ProjectOne.Quests
{
	// 퀘스트 진행 추적 — 게임 이벤트를 QuestBook 의 진행도 갱신으로 옮긴다 (설계 6.2).
	//
	// 카운터형(제작·월드보스 처치)만 여기서 값을 쌓고, 나머지 목표는 판정 때마다 현재 상태를 재평가하므로
	// 계기 이벤트가 오면 QuestChangeEvent 만 다시 알린다 — HUD 와 목록 팝업은 그 이벤트로만 갱신한다.
	// 필드·던전을 가로질러 살아 있어야 해서 **영속** MonoSingleton 이다.
	public sealed class QuestTracker : MonoSingleton<QuestTracker>
	{
		protected override bool Persistent => true;

		// 완료 판정은 재진입한다 — 보상 경험치 지급이 CharacterChangeEvent 를 발행하고
		// 그 핸들러가 다시 완료 판정을 부른다. 안쪽 요청은 플래그로 미뤘다가
		// 바깥 순회가 끝난 뒤 한 번 더 돈다.
		private bool _checking;
		private bool _recheckRequested;

		protected override void Awake()
		{
			base.Awake();

			EventManager.Instance.Subscribe<FieldProgressChangedEvent>(onFieldProgressChanged);
			EventManager.Instance.Subscribe<CharacterLevelUpEvent>(onLevelUp);
			EventManager.Instance.Subscribe<CharacterChangeEvent>(onCharacterChanged);
			EventManager.Instance.Subscribe<PetChangeEvent>(onPetChanged);
			EventManager.Instance.Subscribe<EquipmentChangeEvent>(onEquipmentChanged);
			EventManager.Instance.Subscribe<PresetChangeEvent>(onPresetChanged);
			EventManager.Instance.Subscribe<EquipmentCraftedEvent>(onEquipmentCrafted);
			EventManager.Instance.Subscribe<MercenaryChangedEvent>(onMercenaryChanged);
			EventManager.Instance.Subscribe<WorldBossKilledEvent>(onWorldBossKilled);
			EventManager.Instance.Subscribe<ChallengeChangedEvent>(onChallengeChanged);
		}

		protected override void OnDestroy()
		{
			EventManager.Instance.Unsubscribe<FieldProgressChangedEvent>(onFieldProgressChanged);
			EventManager.Instance.Unsubscribe<CharacterLevelUpEvent>(onLevelUp);
			EventManager.Instance.Unsubscribe<CharacterChangeEvent>(onCharacterChanged);
			EventManager.Instance.Unsubscribe<PetChangeEvent>(onPetChanged);
			EventManager.Instance.Unsubscribe<EquipmentChangeEvent>(onEquipmentChanged);
			EventManager.Instance.Unsubscribe<PresetChangeEvent>(onPresetChanged);
			EventManager.Instance.Unsubscribe<EquipmentCraftedEvent>(onEquipmentCrafted);
			EventManager.Instance.Unsubscribe<MercenaryChangedEvent>(onMercenaryChanged);
			EventManager.Instance.Unsubscribe<WorldBossKilledEvent>(onWorldBossKilled);
			EventManager.Instance.Unsubscribe<ChallengeChangedEvent>(onChallengeChanged);

			base.OnDestroy();
		}

		// 인스턴스 생성만을 목적으로 하는 호출 지점 — Instance 접근이 곧 생성이라 본문이 필요 없다.
		public void Touch()
		{
		}

		// 로그인 직후 호출 — 저장된 진행도로 시작하고 진행할 퀘스트를 연다.
		public void OnDataLoaded()
		{
			Account.Instance.Quests.RefreshCurrent();
			CheckCompletable();
		}

		// CompleteType=Auto 인 퀘스트를 목표 달성 즉시 완료 처리한다.
		// UI 완료형은 플레이어가 눌러야 하므로 여기서 건드리지 않는다.
		public void CheckCompletable()
		{
			if (_checking == true)
			{
				_recheckRequested = true;
				return;
			}

			_checking = true;

			do
			{
				_recheckRequested = false;
				checkOnce();
			}
			while (_recheckRequested == true);

			_checking = false;
		}

		private void checkOnce()
		{
			QuestBook book = Account.Instance.Quests;

			QuestCatalog.BakedQuest baked = book.GetCurrentBaked();
			if (baked == null || baked.row.CompleteType != QuestCompleteType.Auto)
			{
				return;
			}

			book.TryAutoComplete(baked.row.ID);
		}

		// ── 이벤트 ────────────────────────────────────────────────────

		// 방 클리어·지역 보스 — 방 상태가 바뀔 때마다 온다.
		private void onFieldProgressChanged(FieldProgressChangedEvent e)
		{
			reevaluate();
		}

		// 도전 콘텐츠 단계(ChallengeClear).
		private void onChallengeChanged(ChallengeChangedEvent e)
		{
			reevaluate();
		}

		private void onLevelUp(CharacterLevelUpEvent e)
		{
			reevaluate();
		}

		// 영구 능력치 변경(장착·강화·스킬) — ReachBattlePower 목표가 풀릴 수 있어 재평가한다.
		private void onCharacterChanged(CharacterChangeEvent e)
		{
			reevaluate();
		}

		// 펫 보유 효과는 Loadout 을 거치지 않고 다시 굽는다 — 전투력이 바뀌므로 같은 재평가를 한다.
		private void onPetChanged(PetChangeEvent e)
		{
			reevaluate();
		}

		// 강화 단계(EquipEnhance)·획득한 장비.
		private void onEquipmentChanged(EquipmentChangeEvent e)
		{
			reevaluate();
		}

		// 장착 부위(EquipWear).
		private void onPresetChanged(PresetChangeEvent e)
		{
			reevaluate();
		}

		private void onEquipmentCrafted(EquipmentCraftedEvent e)
		{
			Account.Instance.Quests.AddCraft();
			reevaluate();
		}

		private void onWorldBossKilled(WorldBossKilledEvent e)
		{
			Account.Instance.Quests.AddWorldBossKill(e.BossId);
			reevaluate();
		}

		// 작위(RankUp).
		private void onMercenaryChanged(MercenaryChangedEvent e)
		{
			reevaluate();
		}

		private void reevaluate()
		{
			CheckCompletable();
			publishActive();
		}

		// 진행도가 바뀌었을 수 있는 퀘스트를 알린다. HUD 는 이 이벤트로만 갱신한다.
		private void publishActive()
		{
			QuestProgress current = Account.Instance.Quests.Current;
			if (current.IsActive == false)
			{
				return;
			}

			EventManager.Instance.Publish(new QuestChangeEvent(current.questId));
		}
	}
}
