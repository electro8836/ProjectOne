using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public class Loader
    {
        // filename만 받는 functor - 경로는 호출부에서 클로저로 처리
        public delegate bool Parser( BinaryReader reader, ref string error );
        public delegate BinaryReader OpenFileFunctor( string filename );
        public delegate void Callback( string filename );

        public string Error { get; private set; }
        public string CurrentFile { get; private set; }

        public bool LoadAll( OpenFileFunctor open_file_functor, Callback callback )
        {
            BinaryReader reader = null;

            #region Table - BanWord
            {
                CurrentFile = Table_BanWord.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_BanWord._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - BadWord_KR
            {
                CurrentFile = Table_BadWord_KR.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_BadWord_KR._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - BadWord_US
            {
                CurrentFile = Table_BadWord_US.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_BadWord_US._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - BadWord_JP
            {
                CurrentFile = Table_BadWord_JP.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_BadWord_JP._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - BattlePower_Stat
            {
                CurrentFile = Table_BattlePower_Stat.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_BattlePower_Stat._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - BattlePower_Option
            {
                CurrentFile = Table_BattlePower_Option.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_BattlePower_Option._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - Buff
            {
                CurrentFile = Table_Buff.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_Buff._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - CharacterStat
            {
                CurrentFile = Table_CharacterStat.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_CharacterStat._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - CharacterLevelExp
            {
                CurrentFile = Table_CharacterLevelExp.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_CharacterLevelExp._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - CodexCategory
            {
                CurrentFile = Table_CodexCategory.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_CodexCategory._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - CodexKillMilestone
            {
                CurrentFile = Table_CodexKillMilestone.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_CodexKillMilestone._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - CodexCompletion
            {
                CurrentFile = Table_CodexCompletion.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_CodexCompletion._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - CommonSkill
            {
                CurrentFile = Table_CommonSkill.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_CommonSkill._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - CommonSkillGrade
            {
                CurrentFile = Table_CommonSkillGrade.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_CommonSkillGrade._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - CommonSkillLevel
            {
                CurrentFile = Table_CommonSkillLevel.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_CommonSkillLevel._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - CommonSkillGradeBonus
            {
                CurrentFile = Table_CommonSkillGradeBonus.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_CommonSkillGradeBonus._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - CommonSkillSummon
            {
                CurrentFile = Table_CommonSkillSummon.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_CommonSkillSummon._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - CommonSkillModule
            {
                CurrentFile = Table_CommonSkillModule.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_CommonSkillModule._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - Consumable
            {
                CurrentFile = Table_Consumable.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_Consumable._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - Costume
            {
                CurrentFile = Table_Costume.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_Costume._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - ItemEnhance
            {
                CurrentFile = Table_ItemEnhance.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_ItemEnhance._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - ItemEnhanceTier
            {
                CurrentFile = Table_ItemEnhanceTier.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_ItemEnhanceTier._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - ItemPromotion
            {
                CurrentFile = Table_ItemPromotion.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_ItemPromotion._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - ItemTransfer
            {
                CurrentFile = Table_ItemTransfer.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_ItemTransfer._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - Currency
            {
                CurrentFile = Table_Currency.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_Currency._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - DailyBonus
            {
                CurrentFile = Table_DailyBonus.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_DailyBonus._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - Equipment
            {
                CurrentFile = Table_Equipment.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_Equipment._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - EquipOption
            {
                CurrentFile = Table_EquipOption.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_EquipOption._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - EquipQuality
            {
                CurrentFile = Table_EquipQuality.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_EquipQuality._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - EquipGradeWeight
            {
                CurrentFile = Table_EquipGradeWeight.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_EquipGradeWeight._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - ForgeRecipe
            {
                CurrentFile = Table_ForgeRecipe.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_ForgeRecipe._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - ForgeReforge
            {
                CurrentFile = Table_ForgeReforge.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_ForgeReforge._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - Item
            {
                CurrentFile = Table_Item.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_Item._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - Localization
            {
                CurrentFile = Table_Localization.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_Localization._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - Map
            {
                CurrentFile = Table_Map.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_Map._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - World
            {
                CurrentFile = Table_World.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_World._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - Field
            {
                CurrentFile = Table_Field.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_Field._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - FieldRoom
            {
                CurrentFile = Table_FieldRoom.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_FieldRoom._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - FieldEncounter
            {
                CurrentFile = Table_FieldEncounter.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_FieldEncounter._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - Dungeon
            {
                CurrentFile = Table_Dungeon.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_Dungeon._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - FieldAltar
            {
                CurrentFile = Table_FieldAltar.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_FieldAltar._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - FieldAltarStage
            {
                CurrentFile = Table_FieldAltarStage.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_FieldAltarStage._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - WorldBoss
            {
                CurrentFile = Table_WorldBoss.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_WorldBoss._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - WorldBossMultiplier
            {
                CurrentFile = Table_WorldBossMultiplier.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_WorldBossMultiplier._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - RoomMutation
            {
                CurrentFile = Table_RoomMutation.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_RoomMutation._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - RoomMutationRisk
            {
                CurrentFile = Table_RoomMutationRisk.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_RoomMutationRisk._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - RoomMutationCount
            {
                CurrentFile = Table_RoomMutationCount.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_RoomMutationCount._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - MercenaryRank
            {
                CurrentFile = Table_MercenaryRank.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_MercenaryRank._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - MercenaryTrial
            {
                CurrentFile = Table_MercenaryTrial.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_MercenaryTrial._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - Contract
            {
                CurrentFile = Table_Contract.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_Contract._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - ContractGradeWeight
            {
                CurrentFile = Table_ContractGradeWeight.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_ContractGradeWeight._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - ContractGrade
            {
                CurrentFile = Table_ContractGrade.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_ContractGrade._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - ContractKind
            {
                CurrentFile = Table_ContractKind.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_ContractKind._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - Bounty
            {
                CurrentFile = Table_Bounty.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_Bounty._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - Monster
            {
                CurrentFile = Table_Monster.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_Monster._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - MonsterStat
            {
                CurrentFile = Table_MonsterStat.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_MonsterStat._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - MonsterSpawn
            {
                CurrentFile = Table_MonsterSpawn.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_MonsterSpawn._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - BossMonsterPhase
            {
                CurrentFile = Table_BossMonsterPhase.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_BossMonsterPhase._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - MonsterSkillSet
            {
                CurrentFile = Table_MonsterSkillSet.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_MonsterSkillSet._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - Npc
            {
                CurrentFile = Table_Npc.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_Npc._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - NpcSpawn
            {
                CurrentFile = Table_NpcSpawn.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_NpcSpawn._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - NpcDialog
            {
                CurrentFile = Table_NpcDialog.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_NpcDialog._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - Option
            {
                CurrentFile = Table_Option.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_Option._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - HeroPass
            {
                CurrentFile = Table_HeroPass.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_HeroPass._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - HeroPassLevelExp
            {
                CurrentFile = Table_HeroPassLevelExp.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_HeroPassLevelExp._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - HeroPassExpInfo
            {
                CurrentFile = Table_HeroPassExpInfo.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_HeroPassExpInfo._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - Pet
            {
                CurrentFile = Table_Pet.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_Pet._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - PetEnhance
            {
                CurrentFile = Table_PetEnhance.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_PetEnhance._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - PetPromotion
            {
                CurrentFile = Table_PetPromotion.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_PetPromotion._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - Projectile
            {
                CurrentFile = Table_Projectile.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_Projectile._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - Quest
            {
                CurrentFile = Table_Quest.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_Quest._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - Reward
            {
                CurrentFile = Table_Reward.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_Reward._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - RewardItemPool
            {
                CurrentFile = Table_RewardItemPool.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_RewardItemPool._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - ShopCategory
            {
                CurrentFile = Table_ShopCategory.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_ShopCategory._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - ShopGoodsGroup
            {
                CurrentFile = Table_ShopGoodsGroup.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_ShopGoodsGroup._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - ShopGoods
            {
                CurrentFile = Table_ShopGoods.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_ShopGoods._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - Skill
            {
                CurrentFile = Table_Skill.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_Skill._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - SkillEffect
            {
                CurrentFile = Table_SkillEffect.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_SkillEffect._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - SkillModifier
            {
                CurrentFile = Table_SkillModifier.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_SkillModifier._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - SkillParamDef
            {
                CurrentFile = Table_SkillParamDef.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_SkillParamDef._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - Stat
            {
                CurrentFile = Table_Stat.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_Stat._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - StatDetail
            {
                CurrentFile = Table_StatDetail.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_StatDetail._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - Summon
            {
                CurrentFile = Table_Summon.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_Summon._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - TalentNode
            {
                CurrentFile = Table_TalentNode.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_TalentNode._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            #region Table - TalentEngravePoint
            {
                CurrentFile = Table_TalentEngravePoint.Filename;
                reader = open_file_functor( CurrentFile );
                if( Load( reader, Table_TalentEngravePoint._parser ) == false ) {
                    return false;
                }
                if( callback != null ) { callback( CurrentFile ); }
            }
            #endregion

            return true;
        }

        public bool Load( BinaryReader reader, Parser parser )
        {
            if( reader == null ) {
                Error = "EDT BinaryReader is null.";
                return false;
            }
            try {
                int rowCount = reader.ReadInt32();
                for( int i = 0; i < rowCount; i++ ) {
                    string error = string.Empty;
                    if( parser( reader, ref error ) == false ) {
                        Error = error;
                        reader.Close();
                        return false;
                    }
                }
                reader.Close();
            } catch( Exception e ) {
                Error = e.Message;
                return false;
            }
            return true;
        }
    }
}
