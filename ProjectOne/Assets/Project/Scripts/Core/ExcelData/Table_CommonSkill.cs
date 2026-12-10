using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_CommonSkill
    {
        public class Row {
            public int ID { get; set; } = 0;
            public Skill SkillID { get; set; } = Skill.None;
            public ItemGradeType Grade { get; set; } = ItemGradeType.None;
            public ItemGradeType MaxGrade { get; set; } = ItemGradeType.None;
            public ModuleCategory Category { get; set; } = ModuleCategory.None;
            public ModulePath Path { get; set; } = ModulePath.None;
        }

        public const string Filename = "edt_commonskill.bytes";
        public const TableType Type = TableType.TableCommonSkill;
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
                row.SkillID = (Skill)reader.ReadInt32();
                row.Grade = (ItemGradeType)reader.ReadInt32();
                row.MaxGrade = (ItemGradeType)reader.ReadInt32();
                row.Category = (ModuleCategory)reader.ReadInt32();
                row.Path = (ModulePath)reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
