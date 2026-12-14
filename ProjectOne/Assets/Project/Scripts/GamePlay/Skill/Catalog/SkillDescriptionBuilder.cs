using System.Collections.Generic;
using System.Text;
using EDT;
using ProjectOne.Localizing;

namespace ProjectOne.Skill
{
	// 스킬 설명 문구 생성 — 테이블 값에서 사람이 읽는 문장을 만든다.
	//
	// 구버전은 효과 슬롯 7개를 순회했으나, 신규 구조는 EffectID_01/02 + ChainEffectIDs 그래프다.
	// 연쇄는 "적중 시 추가로" 일어나는 것이므로 들여쓰기 대신 접속 문구로 잇는다.
	public static class SkillDescriptionBuilder
	{
		// 테이블 원본 기준 설명 — 소유자가 없는 화면(도감 등)이 쓴다.
		public static string Build(EDT.Skill skillId)
		{
			return Build(ResolvedSkill.CreatePassthrough(skillId));
		}

		// 리졸브 결과 기준 설명 — 플레이어가 실제로 보는 수치와 일치한다.
		// 트리·장비 옵션이 붙은 뒤의 사거리·쿨타임·계수를 그대로 읽는다.
		public static string Build(ResolvedSkill resolved)
		{
			if (resolved == null || resolved.IsValid == false)
			{
				return string.Empty;
			}

			Table_Skill.Row row = resolved.Row;
			StringBuilder sb = new StringBuilder(256);

			string prefix = castingPrefix(row);
			if (string.IsNullOrEmpty(prefix) == false)
			{
				sb.Append(prefix);
			}

			// 소환의 탐색 범위는 부를지 말지를 가릴 뿐이라 적지 않는다.
			string range = (row.Form == AttackForm.Summon) ? string.Empty : rangePhrase(row);
			if (string.IsNullOrEmpty(range) == false)
			{
				sb.Append(range).Append(' ');
			}

			// Append 로 붙은 효과까지 포함하려면 테이블 슬롯이 아니라 리졸브 목록을 순회해야 한다.
			for (int i = 0; i < resolved.Effects.Count; i++)
			{
				// 직선을 벤 자리가 늦게 다시 터지는 효과 — 첫 타격과 구분되게 언제 터지는지 적는다.
				Table_SkillEffect.Row effect = resolved.Effects[i];
				float delay = row.AnimLength * effect.EffectTime;
				if (effect.EffectOrigin == SkillEffectOrigin.Location && row.ScanType == SkillScanTypes.Line && delay > 0f)
				{
					sb.Append('\n').Append(Loc.Format(Localization.SkillDesc_Delay, delay.ToString("0.##"))).Append(' ');
				}

				appendEffectRow(sb, effect, 0);
			}

			if (row.Cooldown > 0f)
			{
				sb.Append('\n').Append(Loc.Format(Localization.SkillDesc_Cooldown, row.Cooldown.ToString("0.##")));
			}

			return sb.ToString();
		}

		// ── 효과 ──────────────────────────────────────────────────────

		static void appendEffect(StringBuilder sb, SkillEffect effectId, int depth)
		{
			if (effectId == SkillEffect.None || depth > SkillConstants.CHAIN_DEPTH_LIMIT)
			{
				return;
			}

			// 연쇄 효과는 리졸브 목록에 없으므로 테이블에서 읽는다.
			appendEffectRow(sb, Table_SkillEffect.Get(effectId), depth);
		}

		static void appendEffectRow(StringBuilder sb, Table_SkillEffect.Row row, int depth)
		{
			if (row == null || depth > SkillConstants.CHAIN_DEPTH_LIMIT)
			{
				return;
			}

			string text = describe(row);
			if (string.IsNullOrEmpty(text) == false)
			{
				if (sb.Length > 0 && sb[sb.Length - 1] != ' ' && sb[sb.Length - 1] != '\n')
				{
					sb.Append('\n');
				}

				sb.Append(text);
			}

			// 연쇄는 부모가 적중했을 때만 일어난다 — 문구도 조건으로 잇는다.
			if (row.ChainEffectIDs == null)
			{
				return;
			}

			for (int i = 0; i < row.ChainEffectIDs.Length; i++)
			{
				appendEffect(sb, row.ChainEffectIDs[i], depth + 1);
			}
		}

		static string describe(Table_SkillEffect.Row row)
		{
			switch (row.EffectType)
			{
				case SkillEffectTypes.Damage:
				{
					DamageParams p;
					if (SkillEffectParams.TryParseDamage(row, out p) == false)
					{
						return string.Empty;
					}

					StringBuilder sb = new StringBuilder(64);
					if (p.ScaleStat != Stat.None && p.Ratio != 0f)
					{
						sb.Append(Loc.Format(Localization.SkillDesc_StatRatio, SkillTextNames.StatName(p.ScaleStat), (p.Ratio * 100f).ToString("0.##")));
					}

					if (p.FlatValue != 0f)
					{
						if (sb.Length > 0)
						{
							sb.Append(" + ");
						}

						sb.Append(p.FlatValue.ToString("0.##"));
					}

					string text = (p.HitCount > 1) ? Loc.Format(Localization.SkillDesc_DamageRepeat, sb.ToString(), p.HitCount) : Loc.Format(Localization.SkillDesc_Damage, sb.ToString());
					if (row.BleedBonus > 0f)
					{
						text += " " + Loc.Format(Localization.SkillDesc_BleedBonus, (1f + row.BleedBonus).ToString("0.##"));
					}

					return text;
				}

				case SkillEffectTypes.Heal:
				{
					HealParams p;
					if (SkillEffectParams.TryParseHeal(row, out p) == false)
					{
						return string.Empty;
					}

					StringBuilder sb = new StringBuilder(64);
					if (p.ScaleStat != Stat.None && p.Ratio != 0f)
					{
						sb.Append(Loc.Format(Localization.SkillDesc_StatRatio, SkillTextNames.StatName(p.ScaleStat), (p.Ratio * 100f).ToString("0.##")));
					}

					if (p.FlatValue != 0f)
					{
						if (sb.Length > 0)
						{
							sb.Append(" + ");
						}

						sb.Append(p.FlatValue.ToString("0.##"));
					}

					string text = Loc.Format(Localization.SkillDesc_Heal, sb.ToString());
					if (p.TickCount > 1)
					{
						text += " " + Loc.Format(Localization.SkillDesc_HealTick, p.TickInterval.ToString("0.##"), p.TickCount);
					}

					return text;
				}

				case SkillEffectTypes.Buff:
				{
					BuffParams p;
					if (SkillEffectParams.TryParseBuff(row, out p) == false)
					{
						return string.Empty;
					}

					Table_Buff.Row buff = Table_Buff.Get(p.RefID);
					string name = (buff != null && buff.Name != Localization.None) ? Loc.Get(buff.Name) : p.RefID.ToString();

					string text = (p.Duration > 0f) ? Loc.Format(Localization.SkillDesc_GrantTime, name, p.Duration.ToString("0.##")) : Loc.Format(Localization.SkillDesc_Grant, name);
					if (p.Chance < 1f)
					{
						text += " " + Loc.Format(Localization.SkillDesc_GrantChance, (p.Chance * 100f).ToString("0.##"));
					}

					return text;
				}

				case SkillEffectTypes.StatChange:
				{
					StatChangeParams p;
					if (SkillEffectParams.TryParseStatChange(row, out p) == false)
					{
						return string.Empty;
					}

					return SkillTextNames.FormatStatDetail(p.StatDetailID, p.Value);
				}

				case SkillEffectTypes.Projectile:
				{
					ProjectileParams p;
					if (SkillEffectParams.TryParseProjectile(row, out p) == false)
					{
						return string.Empty;
					}

					string text = (p.Count > 1) ? Loc.Format(Localization.SkillDesc_ProjectileCount, p.Count) : Loc.Get(Localization.SkillDesc_Projectile);

					// 피해량은 투사체의 적중 효과에 있다 — 맞았을 때 무엇을 주는지까지 이어 적는다.
					Table_Projectile.Row projectile = Table_Projectile.Get(p.RefID);
					Table_SkillEffect.Row hit = (projectile != null) ? Table_SkillEffect.Get(projectile.HitEffectID_1) : null;
					if (hit == null || hit.EffectType != SkillEffectTypes.Damage)
					{
						return text;
					}

					string damage = describe(hit);
					if (projectile.ExplodeRadius > 0f)
					{
						damage = Loc.Format(Localization.SkillDesc_Explode, projectile.ExplodeRadius.ToString("0.##"), damage);
					}

					if (p.Count > 1)
					{
						damage = Loc.Format(Localization.SkillDesc_PerShot, damage);
					}

					return text + ", " + damage;
				}

				case SkillEffectTypes.Summon:
				{
					SummonParams p;
					if (SkillEffectParams.TryParseSummon(row, out p) == false)
					{
						return string.Empty;
					}

					string text = (p.Count > 1) ? Loc.Format(Localization.SkillDesc_SummonCount, p.Count) : Loc.Get(Localization.SkillDesc_Summon);
					if (p.Duration > 0f)
					{
						text += " " + Loc.Format(Localization.SkillDesc_SummonTime, p.Duration.ToString("0.##"));
					}

					// 피해량은 소환물의 공격에 있다 — 무엇을 하는 소환물인지까지 이어 적는다.
					Table_Summon.Row summon = Table_Summon.Get(p.RefID);
					Table_Skill.Row attack = (summon != null) ? Table_Skill.Get(summon.SkillID_1) : null;
					Table_SkillEffect.Row hit = (attack != null) ? Table_SkillEffect.Get(attack.EffectID_01) : null;
					if (hit == null || hit.EffectType != SkillEffectTypes.Damage)
					{
						return text;
					}

					return text + "\n" + Loc.Format(Localization.SkillDesc_SummonAttack, castingPrefix(attack) + rangePhrase(attack) + " " + describe(hit));
				}

				case SkillEffectTypes.Force:
				{
					ForceParams p;
					if (SkillEffectParams.TryParseForce(row, out p) == false)
					{
						return string.Empty;
					}

					return (p.ForceType == ForceType.Pull) ? Loc.Get(Localization.SkillDesc_Pull) : Loc.Get(Localization.SkillDesc_Push);
				}

				case SkillEffectTypes.CooldownReduce:
				{
					CooldownReduceParams p;
					if (SkillEffectParams.TryParseCooldownReduce(row, out p) == false)
					{
						return string.Empty;
					}

					if (p.Ratio >= 1f)
					{
						return Loc.Get(Localization.SkillDesc_CooldownReset);
					}

					return Loc.Get(Localization.SkillDesc_CooldownReduce);
				}

				case SkillEffectTypes.BuffConsume:
				{
					BuffConsumeParams p;
					if (SkillEffectParams.TryParseBuffConsume(row, out p) == false)
					{
						return string.Empty;
					}

					Table_Buff.Row buff = Table_Buff.Get(p.RefID);
					string name = (buff != null && buff.Name != Localization.None) ? Loc.Get(buff.Name) : p.RefID.ToString();
					string amount = (p.Count <= 0) ? Loc.Get(Localization.SkillDesc_AllStacks) : Loc.Format(Localization.SkillDesc_Stacks, p.Count);
					if (p.DamagePerStack > 0f && p.ScaleStat != Stat.None)
					{
						return Loc.Format(Localization.SkillDesc_ConsumeDamage, name, amount, SkillTextNames.StatName(p.ScaleStat), (p.DamagePerStack * 100f).ToString("0.##"));
					}

					return Loc.Format(Localization.SkillDesc_Consume, name, amount);
				}

				case SkillEffectTypes.Execute:
				{
					ExecuteParams p;
					if (SkillEffectParams.TryParseExecute(row, out p) == false)
					{
						return string.Empty;
					}

					return Loc.Format(Localization.SkillDesc_Execute, (p.HpThreshold * 100f).ToString("0.##"), SkillTextNames.StatName(p.ScaleStat), (p.Ratio * 100f).ToString("0.##"));
				}

				case SkillEffectTypes.BuffStack:
				{
					BuffStackParams p;
					if (SkillEffectParams.TryParseBuffStack(row, out p) == false)
					{
						return string.Empty;
					}

					Table_Buff.Row buff = Table_Buff.Get(p.RefID);
					string name = (buff != null && buff.Name != Localization.None) ? Loc.Get(buff.Name) : p.RefID.ToString();
					string amount = (p.Count <= 0) ? Loc.Get(Localization.SkillDesc_MaxStacks) : Loc.Format(Localization.SkillDesc_Stacks, p.Count);
					return Loc.Format(Localization.SkillDesc_GrantStacks, name, amount);
				}

				case SkillEffectTypes.NormalAttack:
				{
					NormalAttackParams p;
					if (SkillEffectParams.TryParseNormalAttack(row, out p) == false)
					{
						return string.Empty;
					}

					return Loc.Format((p.Circle == true) ? Localization.SkillDesc_ExtraHitCircle : Localization.SkillDesc_ExtraHit, (p.Ratio * 100f).ToString("0.#"));
				}

				case SkillEffectTypes.SkillGrant:
				{
					SkillGrantParams p;
					if (SkillEffectParams.TryParseSkillGrant(row, out p) == false)
					{
						return string.Empty;
					}

					Table_Skill.Row granted = Table_Skill.Get(p.RefID);
					string name = (granted != null && granted.Name != Localization.None) ? Loc.Get(granted.Name) : p.RefID.ToString();
					return (p.Duration > 0f) ? Loc.Format(Localization.SkillDesc_GrantSkill, p.Duration.ToString("0.##"), name) : Loc.Format(Localization.SkillDesc_Grant, name);
				}

				default:
					return string.Empty;
			}
		}

		// ── 머리말 ────────────────────────────────────────────────────

		// 발동 조건과 확률·타수 — 확률이 100% 면 적지 않는다.
		static string castingPrefix(Table_Skill.Row row)
		{
			float param = row.CastingParam;
			string chance = (param > 0f && param < 1f) ? " " + Loc.Format(Localization.SkillDesc_Chance, (param * 100f).ToString("0.##")) : string.Empty;

			switch (row.CastingType)
			{
				case SkillCastingTypes.Passive:   return Loc.Get(Localization.SkillDesc_Passive) + " ";
				case SkillCastingTypes.Aura:      return Loc.Format(Localization.SkillDesc_Aura, param.ToString("0.##")) + " ";
				case SkillCastingTypes.OnHit:     return Loc.Format(Localization.SkillDesc_OnHit, chance) + " ";
				case SkillCastingTypes.OnCrit:    return Loc.Format(Localization.SkillDesc_OnCrit, chance) + " ";
				case SkillCastingTypes.OnCombo:   return Loc.Format(Localization.SkillDesc_OnCombo, param.ToString("0")) + " ";
				case SkillCastingTypes.OnKill:    return Loc.Format(Localization.SkillDesc_OnKill, chance) + " ";
				case SkillCastingTypes.OnDamaged: return Loc.Format(Localization.SkillDesc_OnDamaged, chance) + " ";
				case SkillCastingTypes.OnLowHP:   return Loc.Get(Localization.SkillDesc_OnLowHP) + " ";
				case SkillCastingTypes.OnSwingHit: return Loc.Format(Localization.SkillDesc_OnSwingHit, chance) + " ";
				case SkillCastingTypes.OnBlock:   return Loc.Format(Localization.SkillDesc_OnBlock, chance) + " ";
				case SkillCastingTypes.OnEvade:   return Loc.Format(Localization.SkillDesc_OnEvade, chance) + " ";
				default:                          return string.Empty;
			}
		}

		static string rangePhrase(Table_Skill.Row row)
		{
			switch (row.ScanType)
			{
				case SkillScanTypes.Circle:
					return Loc.Format(Localization.SkillDesc_RangeCircle, row.ScanRange.ToString("0.##"));
				case SkillScanTypes.Sector:
					return Loc.Format(Localization.SkillDesc_RangeSector, row.ScanParam.ToString("0.##"));
				case SkillScanTypes.Line:
					return Loc.Format(Localization.SkillDesc_RangeLine, row.ScanRange.ToString("0.##"));
				case SkillScanTypes.Target:
					return Loc.Format(Localization.SkillDesc_RangeTarget, row.ScanRange.ToString("0.##"));
				case SkillScanTypes.RandomTarget:
					return Loc.Format(Localization.SkillDesc_RangeRandom, row.ScanRange.ToString("0.##"));
				case SkillScanTypes.Jump:
					return Loc.Format(Localization.SkillDesc_RangeJump, row.ScanRange.ToString("0.##"), row.ScanParam.ToString("0.##"));
				default:
					return string.Empty;
			}
		}

		// 스킬 트리의 레벨별 요약 — 레벨마다 별도 스킬 행을 쓰는 구조에서 사용한다.
		public static string[] BuildLevelSummaries(IReadOnlyList<EDT.Skill> levels)
		{
			if (levels == null)
			{
				return new string[0];
			}

			string[] result = new string[levels.Count];
			for (int i = 0; i < levels.Count; i++)
			{
				result[i] = Build(levels[i]);
			}

			return result;
		}
	}
}
