using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_CommonSkillGradeBonus
    {
        public class Row {
            public int ID { get; set; } = 0;
            public int CommonSkillID { get; set; } = 0;
            public ItemGradeType Grade { get; set; } = ItemGradeType.None;
            public SkillModifier ModifierID { get; set; } = SkillModifier.None;
            public float Value { get; set; } = 0f;
            public Localization Desc { get; set; } = Localization.None;
        }

        public const string Filename = "edt_commonskillgradebonus.bytes";
        public const TableType Type = TableType.TableCommonSkillGradeBonus;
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
                row.CommonSkillID = reader.ReadInt32();
                row.Grade = (ItemGradeType)reader.ReadInt32();
                row.ModifierID = (SkillModifier)reader.ReadInt32();
                row.Value = reader.ReadSingle();
                row.Desc = (Localization)reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
