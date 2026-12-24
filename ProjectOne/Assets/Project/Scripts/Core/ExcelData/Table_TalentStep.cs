using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_TalentStep
    {
        public class Row {
            public int ID { get; set; } = 0;
            public int TraitID { get; set; } = 0;
            public int Point { get; set; } = 0;
            public Localization Desc { get; set; } = Localization.None;
            public Option Opt_ID { get; set; } = Option.None;
            public float Opt_Val { get; set; } = 0f;
            public TalentRuleType RuleType { get; set; } = TalentRuleType.None;
            public float RuleVal_1 { get; set; } = 0f;
            public int BattlePower { get; set; } = 0;
        }

        public const string Filename = "edt_talentstep.bytes";
        public const TableType Type = TableType.TableTalentStep;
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
                row.TraitID = reader.ReadInt32();
                row.Point = reader.ReadInt32();
                row.Desc = (Localization)reader.ReadInt32();
                row.Opt_ID = (Option)reader.ReadInt32();
                row.Opt_Val = reader.ReadSingle();
                row.RuleType = (TalentRuleType)reader.ReadInt32();
                row.RuleVal_1 = reader.ReadSingle();
                row.BattlePower = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
