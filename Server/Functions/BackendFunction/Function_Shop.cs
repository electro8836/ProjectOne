using System;
using System.Collections.Generic;
using System.IO;
using BackEnd;
using EDT;
using Newtonsoft.Json;
using ProjectOne.Shared;

namespace BackendFunction
{
	// 상점 — 모든 상품 구매. 구매 횟수 한도(일일 리셋 포함)는 USER_SHOP 에 저장하고 공유 ShopRules 로 판정한다.
	//
	// 보상 그룹은 던전 보상과 같이 서버가 공유 코어(RewardRoller)로 통째로 굴린다(같은 테이블·같은 규칙).
	// 스킬 소환은 보상 그룹 대신 공유 SkillSummonRules 로 추첨한다.
	// 히어로패스는 보상 그룹 대신 패스 활성화가 효과라 [임시] 경로로 따로 처리한다.
	public class ShopFunctions
	{
		public Stream ShopBuy()
		{
			try
			{
				if (GameData.EnsureLoaded(out string loadErr) == false)
				{
					return FuncResult.Error(loadErr);
				}

				if (Backend.HasKey("req") == false)
				{
					return FuncResult.Error("req key is not exist");
				}

				ShopBuyRequest req = JsonConvert.DeserializeObject<ShopBuyRequest>(Backend.Content["req"].ToString());
				if (req == null)
				{
					return FuncResult.Error("req parse failed");
				}

				// 상점은 상인을 만나야 열린다 (퀘스트 설계 2.1).
				if (QuestOps.CheckUnlocked(UnlockContent.Shop, out string lockErr) == false)
				{
					return FuncResult.Error(lockErr);
				}

				// 1. 상품 + 구매 횟수 한도. 히어로패스는 시즌(35일)당 1회라 상점 횟수 대신 패스의 purchased 로 판정한다.
				Table_ShopGoods.Row goods = Table_ShopGoods.Get(req.goodsId);
				if (goods == null)
				{
					return FuncResult.Error("unknown goods: " + req.goodsId);
				}

				// 판매 기간 밖이면 거절한다 — 서버 시계로 판정한다(상점 설계 4.3).
				if (ShopRules.IsOnSale(goods, DateTime.UtcNow) == false)
				{
					return FuncResult.Error("goods not on sale: " + req.goodsId);
				}

				if (goods.GoodsType == EDT.GoodsType.HeroPass)
				{
					return buyHeroPass();
				}

				if (MyData.Load("USER_SHOP", out ShopDto shop, out string shopErr) == false)
				{
					return FuncResult.Error(shopErr);
				}

				// 묶음 구매는 상자와 스킬 소환만 받는다. 장비를 전부 분해하는 오픈은 칸을 쓰지 않아 개수 상한이 없다.
				int count = req.count > 0 ? req.count : 1;
				bool isBox = goods.GoodsType == EDT.GoodsType.Box;
				bool isSummon = goods.GoodsType == EDT.GoodsType.SkillSummon;
				if (isBox == false && req.decomposeAll == true)
				{
					return FuncResult.Error("decompose all is box only: " + req.goodsId);
				}

				if (isBox == false && isSummon == false && count != 1)
				{
					return FuncResult.Error("bulk buy is box or summon only: " + req.goodsId);
				}

				if (isBox == true && req.decomposeAll == false && count > ShopRules.BoxOpenBatchMax)
				{
					return FuncResult.Error("box open count over: " + count);
				}

				if (isSummon == true && count > ShopRules.SkillSummonBatchMax)
				{
					return FuncResult.Error("summon count over: " + count);
				}

				int today = ResetDay.FromUtc(DateTime.UtcNow);
				int remaining = ShopRules.GetRemaining(shop, goods, today);
				if (remaining != ShopRules.UNLIMITED && remaining < count)
				{
					return FuncResult.Error("purchase limit reached: " + req.goodsId);
				}

				if (MyData.Load("USER_INVENTORY", out InventoryDto inventory, out string invErr) == false)
				{
					return FuncResult.Error(invErr);
				}

				if (MyData.Load("USER_CURRENCY", out CurrencyDto currency, out string curErr) == false)
				{
					return FuncResult.Error(curErr);
				}

				if (MyData.Load("USER_PET", out PetDto pet, out string petErr) == false)
				{
					return FuncResult.Error(petErr);
				}

				if (MyData.Load("USER_COSTUME", out CostumeDto costume, out string costumeErr) == false)
				{
					return FuncResult.Error(costumeErr);
				}

				if (MyData.Load("USER_SKILL", out SkillDto skill, out string skillErr) == false)
				{
					return FuncResult.Error(skillErr);
				}

				// 수집품(펫·코스튬)은 보유 중이면 살 수 없다.
				int collectibleId;
				if (ShopRules.TryGetCollectible(goods, out collectibleId) == true
					&& RewardApplier.IsCollectionOwned(pet, costume, collectibleId) == true)
				{
					return FuncResult.Error("already owned: " + collectibleId);
				}

				// 장비가 인벤토리로 들어가는 상자 오픈은 빈칸만큼만 열 수 있다(상자 1개 = 1칸).
				if (isBox == true && req.decomposeAll == false && count > getFreeInventorySlots(inventory))
				{
					return FuncResult.Error("inventory full");
				}

				// 2. 가격 차감 — 메모리에서만. 아래 단계가 실패하면 저장하지 않으므로 차감도 없던 일이 된다.
				if (trySpendPrice(goods, count, inventory, currency, out string priceErr) == false)
				{
					return FuncResult.Error(priceErr);
				}

				// 3. 추첨 → 반영. 상점 보상은 골드 보너스를 받지 않는다(보너스 0‰).
				//    보상 그룹이 없는 상품(광고 제거 등)은 구매 횟수만 남는다.
				RewardApplier applier = new RewardApplier(inventory, currency, pet, costume);
				applier.DecomposeAllEquipment = req.decomposeAll;
				applier.Skill = skill;
				if (goods.RewardGroupID > 0)
				{
					ServerRandomSource rng = new ServerRandomSource();
					List<RolledReward> rolled = new List<RolledReward>();
					for (int i = 0; i < count; i++)
					{
						rolled.Clear();
						RewardRoller.Roll(goods.RewardGroupID, 0, rng, rolled, null);
						if (rolled.Count == 0)
						{
							return FuncResult.Error("goods rolled nothing: " + goods.RewardGroupID);
						}

						applier.ApplyAll(rolled);
					}
				}

				// 스킬 소환은 보상 그룹 대신 공유 소환 규칙으로 횟수만큼 추첨한다 (스킬성장 설계 4.6).
				if (isSummon == true)
				{
					ServerRandomSource rng = new ServerRandomSource();
					for (int i = 0; i < count; i++)
					{
						int skillId = SkillSummonRules.Roll(rng);
						if (skillId <= 0)
						{
							return FuncResult.Error("summon rolled nothing: " + goods.ID);
						}

						RolledReward summoned = new RolledReward();
						summoned.type = RewardType.Item;
						summoned.itemId = skillId;
						summoned.count = 1;
						applier.Apply(summoned, 0);
					}
				}

				// 칸 확장 상품은 보상 대신 최대 칸 수가 늘어난다. 인벤토리는 아래에서 항상 저장된다.
				if (goods.GoodsType == EDT.GoodsType.InventorySlot)
				{
					inventory.inventoryCapacityBonus += goods.GoodsValue;
				}
				else if (goods.GoodsType == EDT.GoodsType.StashSlot)
				{
					inventory.stashCapacityBonus += goods.GoodsValue;
				}

				for (int i = 0; i < count; i++)
				{
					ShopRules.Increase(shop, goods, today);
				}

				// 4. 원자 저장
				List<TransactionValue> tx = new List<TransactionValue>();
				tx.Add(TransactionValue.SetUpdate("USER_INVENTORY", new Where(), toParam(inventory)));
				tx.Add(TransactionValue.SetUpdate("USER_CURRENCY", new Where(), toParam(currency)));
				tx.Add(TransactionValue.SetUpdate("USER_SHOP", new Where(), toParam(shop)));

				if (applier.PetChanged == true)
				{
					tx.Add(TransactionValue.SetUpdate("USER_PET", new Where(), toParam(pet)));
				}

				if (applier.CostumeChanged == true)
				{
					tx.Add(TransactionValue.SetUpdate("USER_COSTUME", new Where(), toParam(costume)));
				}

				if (applier.SkillChanged == true)
				{
					tx.Add(TransactionValue.SetUpdate("USER_SKILL", new Where(), toParam(skill)));
				}

				var txResult = Backend.GameData.TransactionWriteV2(tx);
				if (!txResult.IsSuccess())
				{
					return FuncResult.Error("Transaction failed: " + txResult.GetErrorCode());
				}

				// 펫은 보유만으로 스탯이 붙는다.
				if (applier.PetChanged == true)
				{
					RankOps.Refresh(null, inventory, null, null, pet, costume);
				}

				ShopBuyResponse response = new ShopBuyResponse();
				response.success = true;
				response.rewards = mergeGranted(applier.Granted);
				response.equipments = applier.Equipments;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// 인벤토리 빈칸 수 — 장착 중이거나 보관함에 있는 장비는 칸을 차지하지 않는다(클라 Inventory.InventoryCount 와 같은 기준).
		private static int getFreeInventorySlots(InventoryDto inventory)
		{
			int used = 0;
			for (int i = 0; i < inventory.equipments.Count; i++)
			{
				EquipmentInstanceDto equipment = inventory.equipments[i];
				if (equipment.equippedSlot == (int)EquipSlotTypes.None && equipment.inStash == false)
				{
					used++;
				}
			}

			return InventoryRules.GetInventoryCapacity(inventory.inventoryCapacityBonus) - used;
		}

		// 같은 종류의 지급분을 한 줄로 합친다 — 묶음 오픈의 결과가 상자 수만큼 늘어지지 않게 한다.
		private static GrantedRewardDto[] mergeGranted(GrantedRewardDto[] granted)
		{
			List<GrantedRewardDto> merged = new List<GrantedRewardDto>();
			for (int i = 0; i < granted.Length; i++)
			{
				GrantedRewardDto source = granted[i];
				GrantedRewardDto target = null;
				for (int j = 0; j < merged.Count; j++)
				{
					if (merged[j].rewardType == source.rewardType && merged[j].itemId == source.itemId && merged[j].isBonus == source.isBonus)
					{
						target = merged[j];
						break;
					}
				}

				if (target == null)
				{
					merged.Add(source);
				}
				else
				{
					target.count += source.count;
				}
			}

			return merged.ToArray();
		}

		// 가격 유형별 차감. 재화·아이템만 실제로 차감한다. count 는 한 번에 사는 개수다.
		private static bool trySpendPrice(Table_ShopGoods.Row goods, int count, InventoryDto inventory, CurrencyDto currency, out string err)
		{
			err = null;

			// 곱셈이 넘치면 음수 가격이 되어 차감이 거꾸로 돈다.
			if (goods.Price > 0 && count > int.MaxValue / goods.Price)
			{
				err = "count too large: " + count;
				return false;
			}

			int price = goods.Price * count;

			switch (goods.PriceType)
			{
				case EDT.PriceType.Item:
				{
					int itemId;
					if (ShopRules.TryGetItemPrice(goods, out itemId) == false)
					{
						err = "invalid price: " + goods.ID;
						return false;
					}

					if (InventoryUtil.TrySpendItem(inventory, itemId, price) == false)
					{
						err = "not enough item: " + itemId;
						return false;
					}

					return true;
				}

				case EDT.PriceType.Currency:
				{
					EDT.Currency priceCurrency;
					if (ShopRules.TryGetCurrencyPrice(goods, out priceCurrency) == false)
					{
						err = "invalid price: " + goods.ID;
						return false;
					}

					CurrencyCost cost = new CurrencyCost();
					cost.currency = priceCurrency;
					cost.amount = price;
					List<CurrencyCost> costs = new List<CurrencyCost>();
					costs.Add(cost);

					if (CurrencyUtil.TrySpendAll(currency, costs) == false)
					{
						err = "not enough currency: " + priceCurrency;
						return false;
					}

					return true;
				}

				case EDT.PriceType.Free:
					return true;

				// [임시] 광고 시청·인앱 결제 검증 없이 통과 — 광고 SDK·영수증 검증 연동 시 교체한다.
				case EDT.PriceType.Ad:
				case EDT.PriceType.Cash:
					return true;
			}

			err = "unsupported price type: " + goods.PriceType;
			return false;
		}

		// [임시] 히어로패스 구매 — 결제 검증 없이 이번 시즌 패스를 활성화한다. 결제 단계에서 영수증 검증으로 교체한다.
		// Load 가 EnsureSeason 을 먼저 적용하므로 새 시즌이면 purchased 가 풀려 다시 살 수 있다.
		private static Stream buyHeroPass()
		{
			if (HeroPassOps.Load(out HeroPassDto pass, out string passErr) == false)
			{
				return FuncResult.Error(passErr);
			}

			if (pass.purchased == true)
			{
				return FuncResult.Error("hero pass already purchased");
			}

			pass.purchased = true;

			List<TransactionValue> tx = new List<TransactionValue>();
			tx.Add(HeroPassOps.ToUpdate(pass));

			var txResult = Backend.GameData.TransactionWriteV2(tx);
			if (!txResult.IsSuccess())
			{
				return FuncResult.Error("Transaction failed: " + txResult.GetErrorCode());
			}

			ShopBuyResponse response = new ShopBuyResponse();
			response.success = true;
			return FuncResult.Json(response);
		}

		private static Param toParam(object dto)
		{
			Param param = new Param();
			param.Add("Data", JsonConvert.SerializeObject(dto));
			return param;
		}
	}
}
