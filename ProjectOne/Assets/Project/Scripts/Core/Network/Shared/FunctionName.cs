namespace ProjectOne.Shared
{
	// 뒤끝 함수명 상수 — 클라 호출명과 서버 등록명을 단일 소스로 일치시킨다.
	// 서버(Functions.sln)도 이 파일을 링크 컴파일해 같은 상수를 사용한다.
	public static class FunctionName
	{
		// 뒤끝 콘솔에 등록된 단일 진입점 펑션 이름 — InvokeFunction 의 funcName(= config.json functionName).
		public const string Deployed = "ProjectOneFunction";

		// 진입점 내부 분기용 action 식별자. 클라가 body 의 "action" 에 담아 보내면 서버가 분기한다.
		public const string Warmup = "Warmup";
		public const string GetUserData = "GetUserData";
		public const string SaveLoadout = "SaveLoadout";
		public const string SaveStash = "SaveStash";
		public const string FieldSettle = "FieldSettle";
		public const string FieldSessionRotate = "FieldSessionRotate";
		public const string SaveRuneSlots = "SaveRuneSlots";
		public const string RuneLevelUp = "RuneLevelUp";
		public const string RunePromote = "RunePromote";
		public const string RuneSummon = "RuneSummon";
		public const string ShopBuy = "ShopBuy";
		public const string FieldBossKill = "FieldBossKill";
		public const string BossSummon = "BossSummon";
		public const string FieldRoomClear = "FieldRoomClear";
		public const string FieldFloorReward = "FieldFloorReward";
		public const string OfflineClaim = "OfflineClaim";
		public const string FieldBossRetryStart = "FieldBossRetryStart";
		public const string FieldBossRetry = "FieldBossRetry";
		public const string FieldAltarStart = "FieldAltarStart";
		public const string FieldAltarSettle = "FieldAltarSettle";
		public const string EquipmentEnhance = "EquipmentEnhance";
		public const string EquipmentPromote = "EquipmentPromote";
		public const string EquipmentTransfer = "EquipmentTransfer";
		public const string EquipmentDecompose = "EquipmentDecompose";
		public const string EquipmentDecomposeAll = "EquipmentDecomposeAll";
		public const string SaveEquipmentLock = "SaveEquipmentLock";
		public const string SaveDecomposeSetting = "SaveDecomposeSetting";
		public const string PetEnhance = "PetEnhance";
		public const string PetPromote = "PetPromote";
		public const string SaveAppearance = "SaveAppearance";
		public const string QuestComplete = "QuestComplete";
		public const string SaveQuestProgress = "SaveQuestProgress";
		public const string DailyBonusClaim = "DailyBonusClaim";
		public const string HeroPassClaim = "HeroPassClaim";
		public const string ItemSpend = "ItemSpend";
		public const string MailList = "MailList";
		public const string MailReceive = "MailReceive";
		public const string RankList = "RankList";
		public const string RankProfile = "RankProfile";
		public const string ChangeNickname = "ChangeNickname";
		public const string ForgeCraft = "ForgeCraft";
		public const string ForgeReforge = "ForgeReforge";
		public const string ContractReport = "ContractReport";
		public const string ContractSwap = "ContractSwap";
		public const string ContractAccept = "ContractAccept";
		public const string ContractAbandon = "ContractAbandon";
		public const string ContractBountyStart = "ContractBountyStart";
		public const string ContractBountySettle = "ContractBountySettle";
		public const string MercenaryTrialStart = "MercenaryTrialStart";
		public const string MercenaryTrialSettle = "MercenaryTrialSettle";
		public const string WorldBossStart = "WorldBossStart";
		public const string WorldBossSettle = "WorldBossSettle";
		public const string CodexClaim = "CodexClaim";
		public const string SaveTalent = "SaveTalent";

		// 요청 본문에서 처치 배치 정산(FieldSettleRequest)을 싣는 칸 — 어떤 action 이든 실을 수 있고, 서버가 그 요청보다 먼저 정산한다.
		// 정산 결과는 응답 본문의 같은 이름 칸(FieldSettleEnvelope.fieldSettle)에 붙어 온다.
		public const string FieldSettleKey = "fieldSettle";
	}
}
