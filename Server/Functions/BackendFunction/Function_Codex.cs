using System;
using System.Collections.Generic;
using System.IO;
using BackEnd;
using EDT;
using ProjectOne.Shared;

namespace BackendFunction
{
	// 도감 공용 조작 — 처치 정산(FieldSettle · 월드보스)과 수령이 같이 쓴다. 규칙은 클라와 같은 CodexRules 다.
	public static class CodexOps
	{
		public const string Table = "USER_CODEX";

		public static bool Load(out CodexDto dto, out string err)
		{
			if (MyData.Load(Table, out dto, out err) == false)
			{
				return false;
			}

			ensureLists(dto);
			return true;
		}

		public static TransactionValue ToUpdate(CodexDto dto)
		{
			return TransactionValue.SetUpdate(Table, new Where(), MyData.ToParam(dto));
		}

		private static void ensureLists(CodexDto dto)
		{
			if (dto.kills == null)
			{
				dto.kills = new List<CodexKillDto>();
			}

			if (dto.claimedEquipments == null)
			{
				dto.claimedEquipments = new List<int>();
			}

			if (dto.completions == null)
			{
				dto.completions = new List<int>();
			}
		}
	}

	// 도감 수령 — [모두 받기] 하나로 등록 보상 · 처치 단계 보상 · 완성 보너스를 받는다(도감 설계 5.3).
	public class CodexFunctions
	{
		public Stream CodexClaim()
		{
			try
			{
				if (GameData.EnsureLoaded(out string loadErr) == false)
				{
					return FuncResult.Error(loadErr);
				}

				if (QuestOps.CheckUnlocked(UnlockContent.Codex, out string lockErr) == false)
				{
					return FuncResult.Error(lockErr);
				}

				if (CodexOps.Load(out CodexDto codex, out string codexErr) == false)
				{
					return FuncResult.Error(codexErr);
				}

				if (MyData.Load("USER_INVENTORY", out InventoryDto inventory, out string invErr) == false)
				{
					return FuncResult.Error(invErr);
				}

				if (MyData.Load("USER_CURRENCY", out CurrencyDto currency, out string curErr) == false)
				{
					return FuncResult.Error(curErr);
				}

				List<int> groups = new List<int>();
				List<int> completions = new List<int>();
				if (CodexRules.Claim(codex, inventory.codexEquipments, groups, completions) == 0)
				{
					return FuncResult.Error("nothing to claim");
				}

				RewardApplier applier = new RewardApplier(inventory, currency);
				ServerRandomSource random = new ServerRandomSource();
				List<RolledReward> rolled = new List<RolledReward>();
				for (int i = 0; i < groups.Count; i++)
				{
					RewardRoller.Roll(groups[i], 0, random, rolled, null);
				}

				applier.ApplyAll(rolled);

				List<TransactionValue> tx = new List<TransactionValue>();
				tx.Add(CodexOps.ToUpdate(codex));
				tx.Add(TransactionValue.SetUpdate("USER_INVENTORY", new Where(), MyData.ToParam(inventory)));
				tx.Add(TransactionValue.SetUpdate("USER_CURRENCY", new Where(), MyData.ToParam(currency)));

				var txResult = Backend.GameData.TransactionWriteV2(tx);
				if (!txResult.IsSuccess())
				{
					return FuncResult.Error("Transaction failed: " + txResult.GetErrorCode());
				}

				// 완성 보너스는 전투력을 바꾼다.
				if (completions.Count > 0)
				{
					RankOps.Refresh(null, inventory, null, null, null, null, null, codex);
				}

				CodexClaimResponse response = new CodexClaimResponse();
				response.success = true;
				response.codex = codex;
				response.completions = completions.ToArray();
				response.rewards = applier.Granted;
				response.equipments = applier.Equipments;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}
	}
}
