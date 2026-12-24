using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_Equipment
    {
        public class Row {
            public int ID { get; set; } = 0;
            public EquipSlotTypes EquipSlotType { get; set; } = EquipSlotTypes.None;
            public WeaponType WeaponType { get; set; } = WeaponType.None;
            public WeaponShape WeaponShape { get; set; } = WeaponShape.None;
            public ItemGradeType MaxGrade { get; set; } = ItemGradeType.None;
            public int EquipOptionGroupID { get; set; } = 0;
            public string Model { get; set; } = string.Empty;
            public Skill NormalAttackSkill { get; set; } = Skill.None;
            public string AnimControllerName { get; set; } = string.Empty;
            public string WeaponFX { get; set; } = string.Empty;
            public string WeaponHold { get; set; } = string.Empty;
            public int Tier { get; set; } = 0;
            public Skill SpecialSkill { get; set; } = Skill.None;
            public WeaponRangeType RangeType { get; set; } = WeaponRangeType.None;
            public int SpecialBattlePower { get; set; } = 0;
            public SpecialForm SpecialForm { get; set; } = SpecialForm.None;
            public Skill EmpowerAttack { get; set; } = Skill.None;
            public float ManaOnHit { get; set; } = 0f;
            public float SpecialDuration { get; set; } = 0f;
            public SpecialTrigger SpecialTrigger { get; set; } = SpecialTrigger.None;
            public float SpecialChance { get; set; } = 0f;
            public float SpecialCost { get; set; } = 0f;
            public bool SpecialHoldOnMove { get; set; } = false;
            public Skill[] EffectSkills { get; set; } = Array.Empty<Skill>();
            public Localization EffectDesc { get; set; } = Localization.None;
            public EquipTendency Tendency { get; set; } = EquipTendency.None;
            public float SpecialCooldown { get; set; } = 0f;
        }

        public const string Filename = "edt_equipment.bytes";
        public const TableType Type = TableType.TableEquipment;
        static Dictionary<int, Row> _all = new Dictionary<int, Row>();

        public static Row Get( int id )
        {
            Row row = null;
            _all.TryGetValue( id, out row );
            return row;
        }

        public static Dictionary<int, Row> All()
        {
            return _all;
        }

        public static bool _parser( BinaryReader reader, ref string error )
        {
            try {
                Row row = new Row();
                row.ID = reader.ReadInt32();
                row.EquipSlotType = (EquipSlotTypes)reader.ReadInt32();
                row.WeaponType = (WeaponType)reader.ReadInt32();
                row.WeaponShape = (WeaponShape)reader.ReadInt32();
                row.MaxGrade = (ItemGradeType)reader.ReadInt32();
                row.EquipOptionGroupID = reader.ReadInt32();
                row.Model = reader.ReadString();
                row.NormalAttackSkill = (Skill)reader.ReadInt32();
                row.AnimControllerName = reader.ReadString();
                row.WeaponFX = reader.ReadString();
                row.WeaponHold = reader.ReadString();
                row.Tier = reader.ReadInt32();
                row.SpecialSkill = (Skill)reader.ReadInt32();
                row.RangeType = (WeaponRangeType)reader.ReadInt32();
                row.SpecialBattlePower = reader.ReadInt32();
                row.SpecialForm = (SpecialForm)reader.ReadInt32();
                row.EmpowerAttack = (Skill)reader.ReadInt32();
                row.ManaOnHit = reader.ReadSingle();
                row.SpecialDuration = reader.ReadSingle();
                row.SpecialTrigger = (SpecialTrigger)reader.ReadInt32();
                row.SpecialChance = reader.ReadSingle();
                row.SpecialCost = reader.ReadSingle();
                row.SpecialHoldOnMove = reader.ReadBoolean();
                { int _n = reader.ReadInt32(); row.EffectSkills = new Skill[_n]; for(int _i=0;_i<_n;_i++) row.EffectSkills[_i] = (Skill)reader.ReadInt32(); }
                row.EffectDesc = (Localization)reader.ReadInt32();
                row.Tendency = (EquipTendency)reader.ReadInt32();
                row.SpecialCooldown = reader.ReadSingle();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
