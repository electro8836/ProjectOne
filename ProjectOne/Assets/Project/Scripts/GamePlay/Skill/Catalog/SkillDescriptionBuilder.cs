using System.Collections.Generic;
using System.Text;
using EDT;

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
					sb.Append('\n').Append(delay.ToString("0.##")).Append("초 뒤 같은 자리에 ");
				}

				appendEffectRow(sb, effect, 0);
			}

			if (row.Cooldown > 0f)
			{
				sb.Append("\n재사용 대기시간 ").Append(row.Cooldown.ToString("0.##")).Append("초");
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
						sb.Append(SkillTextNames.StatName(p.ScaleStat))
						  .Append("의 ").Append((p.Ratio * 100f).ToString("0.##")).Append("%");
					}

					if (p.FlatValue != 0f)
					{
						if (sb.Length > 0)
						{
							sb.Append(" + ");
						}

						sb.Append(p.FlatValue.ToString("0.##"));
					}

					sb.Append(" 피해");
					if (p.HitCount > 1)
					{
						sb.Append("를 ").Append(p.HitCount).Append("회 반복");
					}

					if (row.BleedBonus > 0f)
					{
						sb.Append(" (출혈 중인 적에게 ").Append((1f + row.BleedBonus).ToString("0.##")).Append("배)");
					}

					return sb.ToString();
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
						sb.Append(SkillTextNames.StatName(p.ScaleStat))
						  .Append("의 ").Append((p.Ratio * 100f).ToString("0.##")).Append("%");
					}

					if (p.FlatValue != 0f)
					{
						if (sb.Length > 0)
						{
							sb.Append(" + ");
						}

						sb.Append(p.FlatValue.ToString("0.##"));
					}

					sb.Append(" 회복");
					if (p.TickCount > 1)
					{
						sb.Append(" (").Append(p.TickInterval.ToString("0.##")).Append("초마다 ")
						  .Append(p.TickCount).Append("회)");
					}

					return sb.ToString();
				}

				case SkillEffectTypes.Buff:
				{
					BuffParams p;
					if (SkillEffectParams.TryParseBuff(row, out p) == false)
					{
						return string.Empty;
					}

					Table_Buff.Row buff = Table_Buff.Get(p.RefID);
					string name = (buff != null && string.IsNullOrEmpty(buff.Name) == false) ? buff.Name : p.RefID.ToString();

					StringBuilder sb = new StringBuilder(64);
					sb.Append(name);
					if (p.Duration > 0f)
					{
						sb.Append(' ').Append(p.Duration.ToString("0.##")).Append("초");
					}

					sb.Append(" 부여");
					if (p.Chance < 1f)
					{
						sb.Append(" (").Append((p.Chance * 100f).ToString("0.##")).Append("% 확률)");
					}

					return sb.ToString();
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

					string text = (p.Count > 1) ? ("투사체 " + p.Count + "발 발사") : "투사체 발사";

					// 피해량은 투사체의 적중 효과에 있다 — 맞았을 때 무엇을 주는지까지 이어 적는다.
					Table_Projectile.Row projectile = Table_Projectile.Get(p.RefID);
					Table_SkillEffect.Row hit = (projectile != null) ? Table_SkillEffect.Get(projectile.HitEffectID_1) : null;
					if (hit == null || hit.EffectType != SkillEffectTypes.Damage)
					{
						return text;
					}

					string explode = (projectile.ExplodeRadius > 0f) ? "반경 " + projectile.ExplodeRadius.ToString("0.##") + " 폭발로 " : string.Empty;
					return text + ((p.Count > 1) ? ", 발당 " : ", ") + explode + describe(hit);
				}

				case SkillEffectTypes.Summon:
				{
					SummonParams p;
					if (SkillEffectParams.TryParseSummon(row, out p) == false)
					{
						return string.Empty;
					}

					string text = (p.Count > 1) ? ("소환물 " + p.Count + "체 소환") : "소환물 소환";
					if (p.Duration > 0f)
					{
						text += " (" + p.Duration.ToString("0.##") + "초)";
					}

					// 피해량은 소환물의 공격에 있다 — 무엇을 하는 소환물인지까지 이어 적는다.
					Table_Summon.Row summon = Table_Summon.Get(p.RefID);
					Table_Skill.Row attack = (summon != null) ? Table_Skill.Get(summon.SkillID_1) : null;
					Table_SkillEffect.Row hit = (attack != null) ? Table_SkillEffect.Get(attack.EffectID_01) : null;
					if (hit == null || hit.EffectType != SkillEffectTypes.Damage)
					{
						return text;
					}

					return text + "\n소환물 " + castingPrefix(attack) + rangePhrase(attack) + " " + describe(hit);
				}

				case SkillEffectTypes.Force:
				{
					ForceParams p;
					if (SkillEffectParams.TryParseForce(row, out p) == false)
					{
						return string.Empty;
					}

					return (p.ForceType == ForceType.Pull) ? "대상을 끌어당김" : "대상을 밀어냄";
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
						return "재사용 대기시간 초기화";
					}

					return "재사용 대기시간 감소";
				}

				case SkillEffectTypes.BuffConsume:
				{
					BuffConsumeParams p;
					if (SkillEffectParams.TryParseBuffConsume(row, out p) == false)
					{
						return string.Empty;
					}

					Table_Buff.Row buff = Table_Buff.Get(p.RefID);
					string name = (buff != null && string.IsNullOrEmpty(buff.Name) == false) ? buff.Name : p.RefID.ToString();
					string amount = (p.Count <= 0) ? "전부" : (p.Count + "중첩");
					if (p.DamagePerStack > 0f && p.ScaleStat != Stat.None)
					{
						return name + " " + amount + " 소모, 1중첩당 " + SkillTextNames.StatName(p.ScaleStat) + "의 "
							+ (p.DamagePerStack * 100f).ToString("0.##") + "% 피해";
					}

					return name + " " + amount + " 소모 시";
				}

				case SkillEffectTypes.Execute:
				{
					ExecuteParams p;
					if (SkillEffectParams.TryParseExecute(row, out p) == false)
					{
						return string.Empty;
					}

					return "체력 " + (p.HpThreshold * 100f).ToString("0.##") + "% 이하인 대상에게 "
						+ SkillTextNames.StatName(p.ScaleStat) + "의 " + (p.Ratio * 100f).ToString("0.##") + "% 추가 피해";
				}

				case SkillEffectTypes.BuffStack:
				{
					BuffStackParams p;
					if (SkillEffectParams.TryParseBuffStack(row, out p) == false)
					{
						return string.Empty;
					}

					Table_Buff.Row buff = Table_Buff.Get(p.RefID);
					string name = (buff != null && string.IsNullOrEmpty(buff.Name) == false) ? buff.Name : p.RefID.ToString();
					string amount = (p.Count <= 0) ? "최대 중첩까지" : (p.Count + "중첩");
					return name + " " + amount + " 부여";
				}

				case SkillEffectTypes.NormalAttack:
				{
					NormalAttackParams p;
					if (SkillEffectParams.TryParseNormalAttack(row, out p) == false)
					{
						return string.Empty;
					}

					string shape = (p.Circle == true) ? "주변 원형으로 " : string.Empty;
					return shape + "평타 " + (p.Ratio * 100f).ToString("0.#") + "% 추가 타격";
				}

				case SkillEffectTypes.SkillGrant:
				{
					SkillGrantParams p;
					if (SkillEffectParams.TryParseSkillGrant(row, out p) == false)
					{
						return string.Empty;
					}

					Table_Skill.Row granted = Table_Skill.Get(p.RefID);
					string name = (granted != null && string.IsNullOrEmpty(granted.Name) == false) ? granted.Name : p.RefID.ToString();
					return (p.Duration > 0f) ? p.Duration.ToString("0.##") + "초간 " + name + " 부여" : name + " 부여";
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
			string chance = (param > 0f && param < 1f) ? " " + (param * 100f).ToString("0.##") + "% 확률" : string.Empty;

			switch (row.CastingType)
			{
				case SkillCastingTypes.Passive:   return "[상시] ";
				case SkillCastingTypes.Aura:      return "[" + param.ToString("0.##") + "초마다] ";
				case SkillCastingTypes.OnHit:     return "[평타 적중 시" + chance + "] ";
				case SkillCastingTypes.OnCrit:    return "[치명타 시" + chance + "] ";
				case SkillCastingTypes.OnCombo:   return "[평타 " + param.ToString("0") + "타마다] ";
				case SkillCastingTypes.OnKill:    return "[처치 시" + chance + "] ";
				case SkillCastingTypes.OnDamaged: return "[피격 시" + chance + "] ";
				case SkillCastingTypes.OnLowHP:   return "[체력 부족 시] ";
				case SkillCastingTypes.OnSwingHit: return "[스윙 시" + chance + "] ";
				case SkillCastingTypes.OnBlock:   return "[막기 성공 시" + chance + "] ";
				case SkillCastingTypes.OnEvade:   return "[회피 성공 시" + chance + "] ";
				default:                          return string.Empty;
			}
		}

		static string rangePhrase(Table_Skill.Row row)
		{
			switch (row.ScanType)
			{
				case SkillScanTypes.Circle:
					return "반경 " + row.ScanRange.ToString("0.##") + " 내 대상에게";
				case SkillScanTypes.Sector:
					return "전방 " + row.ScanParam.ToString("0.##") + "도 범위의 대상에게";
				case SkillScanTypes.Line:
					return "전방 " + row.ScanRange.ToString("0.##") + " 직선상의 대상에게";
				case SkillScanTypes.Target:
					return "사거리 " + row.ScanRange.ToString("0.##") + " 내 대상에게";
				case SkillScanTypes.RandomTarget:
					return "사거리 " + row.ScanRange.ToString("0.##") + " 내 무작위 대상에게";
				case SkillScanTypes.Jump:
					return "맞은 적 주변 " + row.ScanRange.ToString("0.##") + " 안의 다른 적 " + row.ScanParam.ToString("0.##") + "명에게";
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
