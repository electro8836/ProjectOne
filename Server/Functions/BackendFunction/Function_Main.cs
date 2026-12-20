using System;
using System.IO;
using Amazon.Lambda.Core;
using BackEnd;
using ProjectOne.Shared;

[assembly: LambdaSerializer(typeof(Amazon.Lambda.Serialization.Json.JsonSerializer))]

namespace BackendFunction
{
	// 단일 진입점 — 뒤끝 펑션에 등록된 Lambda 핸들러(BackendFunction.BFunc::Function)와 클래스/메서드 이름이 일치해야 한다.
	// (이름이 다르면 'Unable to load type BackendFunction.BFunc' 로 런타임 로드 실패.)
	// 어셈블리 내에서 (public + 리턴 Stream + 정확히 (Stream, ILambdaContext)) 조건을 만족하는 메서드는
	// 이 하나뿐이어야 한다(다른 핸들러는 인자 없는 내부 메서드로 둔다).
	//
	// 동작: Initialize 후 클라가 보낸 action 키로 실제 처리 핸들러로 분기한다(서버 권위).
	public class BFunc
	{
		public Stream Function(Stream stream, ILambdaContext context)
		{
			try
			{
				Backend.Initialize(ref stream);
			}
			catch (Exception e)
			{
				return FuncResult.Error("Initialize Failed: " + e.ToString());
			}

			MyData.ClearPreloaded();

			// 분기 키(action) 확인 — 클라 BackndFunctionCaller 가 body 의 "action" 에 담아 보낸다.
			if (Backend.HasKey("action") == false)
			{
				return FuncResult.Error("action key is not exist");
			}

			string action = Backend.Content["action"].ToString();

			// 요청 번호가 없으면(백그라운드 저장 등) 그대로 처리한다.
			if (Backend.HasKey(RequestOps.RidKey) == false || RequestOps.IsGuarded(action) == false)
			{
				return dispatchWithSettle(action);
			}

			string rid = Backend.Content[RequestOps.RidKey].ToString();

			try
			{
				// 재전송 — 같은 번호를 이미 처리했으면 그때의 응답을 그대로 돌려준다(두 번 반영하지 않는다).
				if (Backend.HasKey(RequestOps.RetryKey) == true)
				{
					string saved = RequestOps.FindResult(rid);
					if (saved != null)
					{
						return Backend.StringToStream(saved);
					}
				}

				string result = RequestOps.ReadAll(dispatchWithSettle(action));
				if (RequestOps.IsSuccess(result) == true)
				{
					// 기록에 실패해도 요청은 이미 반영됐다 — 성공 응답을 그대로 돌려준다.
					try
					{
						RequestOps.Save(rid, action, result);
					}
					catch (Exception)
					{
					}
				}

				return Backend.StringToStream(result);
			}
			catch (Exception e)
			{
				return FuncResult.Error("Request guard failed: " + e.ToString());
			}
		}

		// 요청에 처치 배치가 실려 왔으면 먼저 정산하고(FieldSettlement.SettleAttached) 결과를 응답에 붙인다.
		// 주운 재화·장비를 쓰는 요청도 서버가 그 처치를 먼저 반영하므로 정산 요청을 따로 보내지 않아도 된다.
		private static Stream dispatchWithSettle(string action)
		{
			FieldSettleResult settled = FieldSettlement.SettleAttached();
			Stream result = dispatch(action);
			if (settled == null)
			{
				return result;
			}

			return FieldSettlement.Attach(result, settled);
		}

		// action → 실제 처리 핸들러.
		private static Stream dispatch(string action)
		{
			switch (action)
			{
				case FunctionName.Warmup:
					return new Auth().Warmup();
				case FunctionName.GetUserData:
					return new Auth().GetUserData();
				case FunctionName.SaveLoadout:
					return new Loadout().SaveLoadout();
				case FunctionName.SaveStash:
					return new StashFunctions().SaveStash();
				case FunctionName.FieldSettle:
					return new FieldSettlement().FieldSettle();
				case FunctionName.FieldSessionRotate:
					return new FieldSettlement().FieldSessionRotate();
				case FunctionName.SaveRuneSlots:
					return new RuneFunctions().SaveRuneSlots();
				case FunctionName.RuneLevelUp:
					return new RuneFunctions().RuneLevelUp();
				case FunctionName.RunePromote:
					return new RuneFunctions().RunePromote();
				case FunctionName.RuneSummon:
					return new RuneFunctions().RuneSummon();
				case FunctionName.ShopBuy:
					return new ShopFunctions().ShopBuy();
				case FunctionName.ItemSpend:
					return new ItemFunctions().ItemSpend();
				case FunctionName.MailList:
					return new MailFunctions().MailList();
				case FunctionName.MailReceive:
					return new MailFunctions().MailReceive();
				case FunctionName.RankList:
					return new RankingFunctions().RankList();
				case FunctionName.RankProfile:
					return new RankingFunctions().RankProfile();
				case FunctionName.ChangeNickname:
					return new NicknameFunctions().ChangeNickname();
				case FunctionName.FieldBossKill:
					return new FieldBoss().FieldBossKill();
				case FunctionName.BossSummon:
					return new FieldBoss().BossSummon();
				case FunctionName.FieldRoomClear:
					return new FieldRoomFunctions().FieldRoomClear();
				case FunctionName.FieldFloorReward:
					return new FieldRoomFunctions().FieldFloorReward();
				case FunctionName.OfflineClaim:
					return new OfflineFunctions().OfflineClaim();
				case FunctionName.FieldBossRetryStart:
					return new FieldRoomFunctions().FieldBossRetryStart();
				case FunctionName.FieldBossRetry:
					return new FieldRoomFunctions().FieldBossRetry();
				case FunctionName.FieldAltarStart:
					return new FieldAltarFunctions().FieldAltarStart();
				case FunctionName.FieldAltarSettle:
					return new FieldAltarFunctions().FieldAltarSettle();
				case FunctionName.EquipmentEnhance:
					return new EquipmentFunctions().EquipmentEnhance();
				case FunctionName.EquipmentPromote:
					return new EquipmentFunctions().EquipmentPromote();
				case FunctionName.EquipmentTransfer:
					return new EquipmentFunctions().EquipmentTransfer();
				case FunctionName.EquipmentDecompose:
					return new EquipmentFunctions().EquipmentDecompose();
				case FunctionName.EquipmentDecomposeAll:
					return new EquipmentFunctions().EquipmentDecomposeAll();
				case FunctionName.SaveEquipmentLock:
					return new EquipmentFunctions().SaveEquipmentLock();
				case FunctionName.SaveDecomposeSetting:
					return new EquipmentFunctions().SaveDecomposeSetting();
				case FunctionName.PetEnhance:
					return new PetFunctions().PetEnhance();
				case FunctionName.PetPromote:
					return new PetFunctions().PetPromote();
				case FunctionName.SaveAppearance:
					return new PetFunctions().SaveAppearance();
				case FunctionName.QuestComplete:
					return new QuestFunctions().QuestComplete();
				case FunctionName.SaveQuestProgress:
					return new QuestFunctions().SaveQuestProgress();
				case FunctionName.DailyBonusClaim:
					return new DailyBonusFunctions().DailyBonusClaim();
				case FunctionName.HeroPassClaim:
					return new HeroPassFunctions().HeroPassClaim();
				case FunctionName.ForgeCraft:
					return new ForgeFunctions().ForgeCraft();
				case FunctionName.ForgeReforge:
					return new ForgeFunctions().ForgeReforge();
				case FunctionName.ContractReport:
					return new MercenaryFunctions().ContractReport();
				case FunctionName.ContractSwap:
					return new MercenaryFunctions().ContractSwap();
				case FunctionName.ContractAccept:
					return new MercenaryFunctions().ContractAccept();
				case FunctionName.ContractAbandon:
					return new MercenaryFunctions().ContractAbandon();
				case FunctionName.ContractBountyStart:
					return new MercenaryFunctions().ContractBountyStart();
				case FunctionName.ContractBountySettle:
					return new MercenaryFunctions().ContractBountySettle();
				case FunctionName.MercenaryTrialStart:
					return new MercenaryFunctions().MercenaryTrialStart();
				case FunctionName.MercenaryTrialSettle:
					return new MercenaryFunctions().MercenaryTrialSettle();
				case FunctionName.WorldBossStart:
					return new WorldBossFunctions().WorldBossStart();
				case FunctionName.WorldBossSettle:
					return new WorldBossFunctions().WorldBossSettle();
				case FunctionName.CodexClaim:
					return new CodexFunctions().CodexClaim();
				case FunctionName.SaveTalent:
					return new TalentFunctions().SaveTalent();
				default:
					return FuncResult.Error("unknown action: " + action);
			}
		}
	}
}
