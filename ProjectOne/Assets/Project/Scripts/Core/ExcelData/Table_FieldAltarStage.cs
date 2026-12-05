using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_FieldAltarStage
    {
        public class Row {
            public int ID { get; set; } = 0;
            public int AltarID { get; set; } = 0;
            public int Stage { get; set; } = 0;
            public int MonsterLevel { get; set; } = 0;
            public int TargetCount { get; set; } = 0;
            public int RewardGroupID { get; set; } = 0;
        }

        public const string Filename = "edt_fieldaltarstage.bytes";
        public const TableType Type = TableType.TableFieldAltarStage;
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
                row.AltarID = reader.ReadInt32();
                row.Stage = reader.ReadInt32();
                row.MonsterLevel = reader.ReadInt32();
                row.TargetCount = reader.ReadInt32();
                row.RewardGroupID = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
