using ProjectOne.Unit;
using EDT;
using System;
using UnityEngine;

namespace ProjectOne.Event
{
		public struct ResourceChangeEvent
		{
				public readonly EDT.Currency CurrencyType;
				public readonly int PreviousAmount;
				public readonly int CurrentAmount;
				public readonly int Delta;

				public ResourceChangeEvent(EDT.Currency currencyType, int previousAmount, int currentAmount)
				{
						this.CurrencyType = currencyType;
						this.PreviousAmount = previousAmount;
						this.CurrentAmount = currentAmount;
						this.Delta = currentAmount - previousAmount;
				}
		}
		
		// 몬스터 처치 알림 — 경험치·드랍 지급과 퀘스트 킬카운트가 구독한다.
		//
		// UnitDiedEvent 와 나누는 이유는 "처치"가 사망의 부분집합이기 때문이다.
		// 스테이지 전환 시 잔존 정리(ClearAlive)는 풀 반환이라 사망도 처치도 아니고,
		// 히어로 사망은 UnitDiedEvent 이지만 처치 보상 대상이 아니다.
		//
		// 킬 크레딧(가해자)을 싣지 않는다 — 싱글플레이 + 히어로 1명이라 판별할 것이 없다.
		public readonly struct MonsterKillEvent
		{
				public readonly int MonsterID;
				public readonly int Level;
				public readonly Vector2 Position;

				// 지역 드랍 그룹 (MonsterSpawn.RewardGroupID). 고유 드랍은 Monster 원형이 갖고 있어 싣지 않는다.
				public readonly int SpawnRewardGroupID;

				// 필드보스(DailyReset 스폰)면 (필드, 스폰 행). 0 이면 일반 처치 — 보상 경로가 갈린다.
				public readonly int FieldBossFieldID;
				public readonly int FieldBossSpawnID;

				public MonsterKillEvent(int monsterID, int level, Vector2 position, int spawnRewardGroupID, int fieldBossFieldID, int fieldBossSpawnID)
				{
						this.MonsterID = monsterID;
						this.Level = level;
						this.Position = position;
						this.SpawnRewardGroupID = spawnRewardGroupID;
						this.FieldBossFieldID = fieldBossFieldID;
						this.FieldBossSpawnID = fieldBossSpawnID;
				}
		}

		// 유닛 사망 글로벌 알림 (퀘스트/킬카운트/사망 알림 UI 등에서 구독).
		// InstanceID: UnitBase.GetID() — 인스턴스 유일 식별
		// TableID:    UnitBase.GetTableID() — CharacterID/MonsterID
		// Position:   사망 시점 HitCenter (드랍 생성 위치 등에서 사용)
		public readonly struct UnitDiedEvent
		{
				public readonly int InstanceID;
				public readonly int TableID;
				public readonly UnitType UnitType;
				public readonly Vector2 Position;

				public UnitDiedEvent(int instanceID, int tableID, UnitType unitType, Vector2 position)
				{
						this.InstanceID = instanceID;
						this.TableID = tableID;
						this.UnitType = unitType;
						this.Position = position;
				}
		}

		// 스킬 실행 시작 알림 (직접 시전 / OnHit 프록 / Casting 시작 포함). 전투로그/이펙트/디버그 등에서 구독.
		public readonly struct SkillCastEvent
		{
				public readonly UnitBase Caster;
				public readonly EDT.Skill SkillId;

				public SkillCastEvent(UnitBase caster, EDT.Skill skillId)
				{
						this.Caster = caster;
						this.SkillId = skillId;
				}
		}

		// OnHitTarget 프록이 피격자 위치에서 발동될 때 — 인디케이터를 해당 월드 위치/방향에 잠시 표시.
		public readonly struct SkillProcAtTargetEvent
		{
				public readonly UnitBase Caster;
				public readonly EDT.Skill SkillId;
				public readonly Vector2 Position;   // 피격자 HitCenter
				public readonly Vector2 Facing;     // 캐스터→피격자 방향

				public SkillProcAtTargetEvent(UnitBase caster, EDT.Skill skillId, Vector2 position, Vector2 facing)
				{
						this.Caster = caster;
						this.SkillId = skillId;
						this.Position = position;
						this.Facing = facing;
				}
		}

		// 피격 알림 (HP 차감 직전, 모든 유닛 공통). 데미지 텍스트/전투로그/디버그 등에서 구독.
		public readonly struct DamageTakenEvent
		{
				public readonly UnitBase Target;
				public readonly UnitBase Attacker;
				public readonly int Damage;
				public readonly int SkillId;   // DamageInfo.SkillID (0=평타 등)
				public readonly bool IsCritical;

				public DamageTakenEvent(UnitBase target, UnitBase attacker, int damage, int skillId, bool isCritical)
				{
						this.Target = target;
						this.Attacker = attacker;
						this.Damage = damage;
						this.SkillId = skillId;
						this.IsCritical = isCritical;
				}
		}

		// 공격 무효화 알림 (회피/막기 — HP 변화가 없다). 데미지 텍스트의 MISS/BLOCK 표시에서 구독.
		// DamageTakenEvent 로는 담을 수 없다 — SkillEffectApplier.dealDamage 가
		// TakeDamage 호출 전에 조기 리턴하므로 그 이벤트 자체가 나가지 않는다.
		public readonly struct DamageAvoidedEvent
		{
				public readonly UnitBase Target;
				public readonly UnitBase Attacker;
				public readonly bool IsBlocked;   // false=회피(MISS), true=막기(BLOCK)

				public DamageAvoidedEvent(UnitBase target, UnitBase attacker, bool isBlocked)
				{
						this.Target = target;
						this.Attacker = attacker;
						this.IsBlocked = isBlocked;
				}
		}

		// 회복 적용 알림 (최대체력 클램프 후 실제로 오른 양). 데미지 텍스트/전투로그 등에서 구독.
		// 풀피라 실제 회복이 0이면 발행하지 않는다 — 0 이 뜨는 팝업을 막는다.
		public readonly struct HealAppliedEvent
		{
				public readonly UnitBase Target;
				public readonly int Amount;

				public HealAppliedEvent(UnitBase target, int amount)
				{
						this.Target = target;
						this.Amount = amount;
				}
		}

		// 브레이크 발동 알림 (게이지 0 도달 또는 보스 패턴 파훼). 데미지 텍스트의 BREAK 표시에서 구독.
		// HP 변화가 없어 DamageTakenEvent 로는 담을 수 없다.
		public readonly struct MonsterBrokenEvent
		{
				public readonly UnitBase Target;

				public MonsterBrokenEvent(UnitBase target)
				{
						this.Target = target;
				}
		}

		// 유닛 스폰 글로벌 알림 (HeroAspect 외 보조 채널 — UI/사운드/튜토리얼 등).
		public readonly struct UnitSpawnedEvent
		{
				public readonly UnitBase Unit;
				public readonly UnitType UnitType;
				public readonly int InstanceID;
				public readonly int TableID;

				public UnitSpawnedEvent(UnitBase unit, UnitType unitType, int instanceID, int tableID)
				{
						this.Unit = unit;
						this.UnitType = unitType;
						this.InstanceID = instanceID;
						this.TableID = tableID;
				}
		}

		// 유저데이터 로드 완료 알림 (DataLoadState가 Account 주입 + 시작데이터 보정 후 발행).
		// DevTester 등 로드 후 후처리(개발 데이터 오버라이드)에서 구독.
		public readonly struct DataLoadedEvent
		{
		}

		// 게임 흐름 상태 전이 완료 알림 (GameFlow가 EnterAsync 성공 후 발행).
		// StateType: 새로 진입한 상태의 구체 타입 (예: typeof(BootState))
		public readonly struct GameStateChangedEvent
		{
				public readonly Type StateType;

				public GameStateChangedEvent(Type stateType)
				{
						this.StateType = stateType;
				}
		}

		// 웨이브 시작 알림 (웨이브 모드 던전). 배너 표시와 진행 게이지 초기화의 근거다.
		//
		// 몬스터 스폰은 이 알림 뒤 고정 지연 후에 일어난다 — UI 연출 시간과 무관하다.
		public readonly struct WaveStartedEvent
		{
				public readonly int CurrentWave;   // 1-based 현재 웨이브
				public readonly int TotalWaves;

				// 이 웨이브에서 처치해야 하는 총 몬스터 수
				public readonly int RequiredKills;

				public WaveStartedEvent(int currentWave, int totalWaves, int requiredKills)
				{
						this.CurrentWave = currentWave;
						this.TotalWaves = totalWaves;
						this.RequiredKills = requiredKills;
				}
		}

		// 스택 아이템 수량 변경 알림 (재료·소모품·수집품). 인벤토리 UI 등에서 구독.
		public readonly struct InventoryChangeEvent
		{
				public readonly int ItemId;
				public readonly int Count;

				public InventoryChangeEvent(int itemId, int count)
				{
						this.ItemId = itemId;
						this.Count = count;
				}
		}

		// 장비 인스턴스 변경 알림 (획득/소멸/강화/승급). Uid=0 이면 목록 전체를 다시 그리라는 뜻.
		public readonly struct EquipmentChangeEvent
		{
				public readonly long Uid;

				public EquipmentChangeEvent(long uid)
				{
						this.Uid = uid;
				}
		}

		// 장착 슬롯 변경 알림 (Uid=0 은 해제). 캐릭터는 하나뿐이므로 슬롯만 싣는다. 장비 UI 등에서 구독.
		public readonly struct PresetChangeEvent
		{
				public readonly EquipSlotTypes Slot;
				public readonly long Uid;

				public PresetChangeEvent(EquipSlotTypes slot, long uid)
				{
						this.Slot = slot;
						this.Uid = uid;
				}
		}

		// 캐릭터 영구 능력치 변경 알림 (장착·강화·마스터리 레벨업·슬롯 변경). 전투력 기준 판정 등에서 구독.
		public readonly struct CharacterChangeEvent
		{
		}

		// 펫 변경 알림 (지급 / 장착·해제 / 강화 / 승급).
		// 보유 효과가 달라지므로 스탯 캐시와 펫 화면 표시를 함께 무효화하는 지점이다.
		public readonly struct PetChangeEvent
		{
			public readonly int Pet;

			public PetChangeEvent(int pet)
			{
				this.Pet = pet;
			}
		}

		// 히어로패스 경험치 증가 알림 — 팝업 진행도 갱신과 레벨업 로그가 구독한다.
		// Level > PrevLevel 이면 이번 적립으로 레벨이 올랐다.
		public readonly struct HeroPassExpChangedEvent
		{
			public readonly int Level;
			public readonly int PrevLevel;

			public HeroPassExpChangedEvent(int level, int prevLevel)
			{
				this.Level = level;
				this.PrevLevel = prevLevel;
			}
		}

		// 용병단 변경 알림 — 의뢰 진행·보고·교체. 용병단 화면과 알림 점이 구독한다.
		public readonly struct MercenaryChangedEvent
		{
		}

		// 공용 스킬 변경 알림 (지급·슬롯·레벨업·승급). Id 는 바뀐 공용 스킬(CommonSkill.ID), 슬롯 비우기면 0.
		public readonly struct SkillBookChangeEvent
		{
			public readonly int Id;

			public SkillBookChangeEvent(int id)
			{
				this.Id = id;
			}
		}

		// 캐릭터 경험치 변경 알림 (적립·서버 권위값 반영). 레벨이 안 바뀌어도 발행한다 — 경험치 게이지용.
		public readonly struct CharacterExpChangeEvent
		{
		}

		// 캐릭터 레벨업 알림. 한 번에 여러 레벨이 올라도 최종 레벨로 1회만 발행한다.
		public readonly struct CharacterLevelUpEvent
		{
			public readonly int Level;

			public CharacterLevelUpEvent(int level)
			{
				this.Level = level;
			}
		}

		// 열린 창이 모두 닫혔을 때 알림 (UIManager가 마지막 창을 닫은 직후 발행).
		// 하단 탭 그룹 등에서 구독해 탭 선택을 해제한다.
		public readonly struct WindowClosedEvent
		{
		}

		// 지도 설정(미니맵 사용·글자·지도 아이콘 표시)이 바뀌었을 때. 미니맵·지도 화면이 구독해 다시 적용한다.
		public readonly struct MapSettingChangedEvent
		{
		}

		// 소모품 사용 시도 결과. 실패해도 발행된다 — 쿨다운 표시·실패 안내가 같은 지점에서 갱신된다.
		public readonly struct ConsumableUsedEvent
		{
				public readonly int ItemId;
				public readonly Consumables.ConsumableUseResult Result;

				public ConsumableUsedEvent(int itemId, Consumables.ConsumableUseResult result)
				{
						this.ItemId = itemId;
						this.Result = result;
				}
		}

		// 퀘스트 상태 변경 (수락 / 진행도 갱신 / 완료 / 포기).
		// 퀘스트 마커와 HUD 는 이 이벤트로만 갱신한다 — 매 프레임 순회 금지 (퀘스트 설계 5.5).
		public readonly struct QuestChangeEvent
		{
				public readonly int QuestId;

				public QuestChangeEvent(int questId)
				{
						this.QuestId = questId;
				}
		}

		// 던전 단계 클리어. QuestTargetType.DungeonClear 판정의 입구다.
		// 최고 클리어 단계 갱신(DungeonProgress)과 같은 시점에 발행된다.
		public readonly struct DungeonStageClearedEvent
		{
				public readonly EDT.Dungeon DungeonType;
				public readonly int Stage;

				public DungeonStageClearedEvent(EDT.Dungeon dungeonType, int stage)
				{
						this.DungeonType = dungeonType;
						this.Stage = stage;
				}
		}

		// 균열 던전 라이프 변경 — 도착지점에 닿은 몬스터만큼 깎인다. 시작 시 1회 발행한다.
		public readonly struct RiftLifeChangedEvent
		{
				public readonly int Life;
				public readonly int MaxLife;

				public RiftLifeChangedEvent(int life, int maxLife)
				{
						this.Life = life;
						this.MaxLife = maxLife;
				}
		}

		// 균열 스킬 게이지 변경. 시작 시 1회 발행해 HUD 가 고른 스킬을 알게 한다.
		public readonly struct RiftGaugeChangedEvent
		{
				public readonly int RiftSkillId;	// RiftSkill.ID
				public readonly int Gauge;
				public readonly int ReqGauge;
				public readonly int MaxGauge;

				public RiftGaugeChangedEvent(int riftSkillId, int gauge, int reqGauge, int maxGauge)
				{
						this.RiftSkillId = riftSkillId;
						this.Gauge = gauge;
						this.ReqGauge = reqGauge;
						this.MaxGauge = maxGauge;
				}
		}

		// HUD 의 균열 스킬 버튼 입력. 사용 가능 판정과 게이지 차감은 RiftDungeonMode 가 한다.
		public readonly struct RiftSkillUseRequestedEvent
		{
		}

		// 던전 단계 시작 (첫 입장 / 결과창에서 재도전·다음 단계).
		// 재진입은 씬·상태를 유지한 채 단계만 바꾸므로 GameStateChangedEvent 로는 잡히지 않는다.
		public readonly struct DungeonStageStartedEvent
		{
				public readonly EDT.Dungeon DungeonType;
				public readonly int Stage;

				public DungeonStageStartedEvent(EDT.Dungeon dungeonType, int stage)
				{
						this.DungeonType = dungeonType;
						this.Stage = stage;
				}
		}

		// 미궁 던전 상자 개봉 수 변경. 시작 시 1회(0/총수) 발행한다.
		public readonly struct LabyrinthChestChangedEvent
		{
				public readonly int Opened;
				public readonly int Total;

				public LabyrinthChestChangedEvent(int opened, int total)
				{
						this.Opened = opened;
						this.Total = total;
				}
		}

		// 코스튬 착용 변경 알림 (무기/바디 코스튬 착용·해제).
		// 무엇이 바뀌었는지 구분할 소비자가 없어 값을 싣지 않는다 — 받는 쪽은 외형을 다시 그리기만 한다.
		public readonly struct CostumeChangeEvent
		{
		}

		// 보상 1건이 인벤/지갑에 실제로 반영됨 (RewardGranter 로컬 지급 경로). 시스템 로그 HUD 가 구독한다.
		// 장비만 Grade/Quality 를 싣는다 — 스택 아이템 등급은 Item 테이블에 있어 받는 쪽이 조회한다.
		public readonly struct RewardAcquiredEvent
		{
				public readonly RewardType Type;
				public readonly int ItemId;
				public readonly EDT.Currency Currency;
				public readonly int Count;
				public readonly ItemGradeType Grade;
				public readonly int Quality;
				public readonly bool IsEquipment;

				public RewardAcquiredEvent(RewardType type, int itemId, EDT.Currency currency, int count, ItemGradeType grade, int quality, bool isEquipment)
				{
						this.Type = type;
						this.ItemId = itemId;
						this.Currency = currency;
						this.Count = count;
						this.Grade = grade;
						this.Quality = quality;
						this.IsEquipment = isEquipment;
				}
		}

		// 갓 얻은 장비가 자동 분해됨 (인벤토리에 들어가지 않는다). 환급 재화의 RewardAcquiredEvent 보다 먼저 발행된다.
		public readonly struct EquipmentAutoDecomposedEvent
		{
				public readonly int ItemId;
				public readonly ItemGradeType Grade;
				public readonly int Quality;

				public EquipmentAutoDecomposedEvent(int itemId, ItemGradeType grade, int quality)
				{
						this.ItemId = itemId;
						this.Grade = grade;
						this.Quality = quality;
				}
		}

		// 인벤토리가 가득 차서 장비 드랍을 줍지 못함. 획득 시도마다 발행된다 — 획득 로그가 쿨타임을 두고 한 줄씩 찍는다.
		public readonly struct InventoryFullEvent
		{
		}

		// 메일 목록·열람 상태가 바뀜 (메일함이 목록을 다시 그릴 때 발행). 메인 HUD 메뉴 배지가 구독한다.
		public readonly struct MailChangedEvent
		{
				public readonly bool HasUnread;

				public MailChangedEvent(bool hasUnread)
				{
						this.HasUnread = hasUnread;
				}
		}

		// 필드 방 입장 (히어로가 방에 선 뒤) — 층 입장·문 이동·순간이동·부활 때마다.
		public readonly struct FieldRoomEnteredEvent
		{
				public readonly int FieldId;
				public readonly int RoomId;

				public FieldRoomEnteredEvent(int fieldId, int roomId)
				{
						this.FieldId = fieldId;
						this.RoomId = roomId;
				}
		}

		// 방 상태·방 게이지가 바뀜. 값은 FieldProgress 에서 읽는다.
		public readonly struct FieldProgressChangedEvent
		{
		}

		// 수호자 조우가 시작되거나 끝남.
		public readonly struct FieldEncounterChangedEvent
		{
				public readonly bool Running;

				public FieldEncounterChangedEvent(bool running)
				{
						this.Running = running;
				}
		}

		// 히어로가 문 구역에 들어가거나 나옴. TargetRoomId 0 이면 문 구역 밖, -1 이면 다음 층 출구.
		// Locked 면 이동 버튼 대신 잠김 안내를 띄운다.
		public readonly struct FieldDoorZoneEvent
		{
				public readonly int TargetRoomId;
				public readonly bool Locked;

				public FieldDoorZoneEvent(int targetRoomId, bool locked)
				{
						this.TargetRoomId = targetRoomId;
						this.Locked = locked;
				}
		}

		// 히어로가 제단 앞에 서거나 떠남. AltarId 0 이면 제단 앞이 아니다. 판 진행 중에는 0 이다.
		public readonly struct FieldAltarZoneEvent
		{
				public readonly int AltarId;

				public FieldAltarZoneEvent(int altarId)
				{
						this.AltarId = altarId;
				}
		}

		// 제단 판 진행 — 시작·끝과 진행 중 목표 수치·남은 초가 바뀔 때마다 발행한다.
		// Progress = 학살 처치 수 · 정예 남은 수 · 파괴 대상 남은 체력(%). Running 이 false 면 판이 끝났다.
		public readonly struct FieldAltarRunEvent
		{
				public readonly bool Running;
				public readonly int AltarId;
				public readonly int Stage;
				public readonly int Progress;
				public readonly int Goal;
				public readonly int RemainSeconds;

				public FieldAltarRunEvent(bool running, int altarId, int stage, int progress, int goal, int remainSeconds)
				{
						this.Running = running;
						this.AltarId = altarId;
						this.Stage = stage;
						this.Progress = progress;
						this.Goal = goal;
						this.RemainSeconds = remainSeconds;
				}
		}

		// 방 이동 페이드. Dark 가 true 면 어두워지고 false 면 밝아진다.
		public readonly struct FieldFadeEvent
		{
				public readonly bool Dark;

				public FieldFadeEvent(bool dark)
				{
						this.Dark = dark;
				}
		}
}