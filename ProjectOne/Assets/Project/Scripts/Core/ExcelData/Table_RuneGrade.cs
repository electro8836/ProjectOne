using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_RuneGrade
    {
        public class Row {
            public int ID { get; set; } = 0;
            public ItemGradeType Grade { get; set; } = ItemGradeType.None;
            public int SummonWeight { get; set; } = 0;
            public int BattlePower { get; set; } = 0;
            public int BattlePowerPerLevel { get; set; } = 0;
            public int BattlePowerPerStar { get; set; } = 0;
        }

        public const string Filename = "edt_runegrade.bytes";
        public const TableType Type = TableType.TableRuneGrade;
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
                row.Grade = (ItemGradeType)reader.ReadInt32();
                row.SummonWeight = reader.ReadInt32();
                row.BattlePower = reader.ReadInt32();
                row.BattlePowerPerLevel = reader.ReadInt32();
                row.BattlePowerPerStar = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
