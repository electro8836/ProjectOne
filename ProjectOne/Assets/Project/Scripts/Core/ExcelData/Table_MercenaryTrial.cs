using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_MercenaryTrial
    {
        public class Row {
            public int ID { get; set; } = 0;
            public int MapID { get; set; } = 0;
            public int MonsterSpawnGroupID { get; set; } = 0;
            public int MonsterLevel { get; set; } = 0;
            public int TimeLimit { get; set; } = 0;
            public int RequiredMerit { get; set; } = 0;
        }

        public const string Filename = "edt_mercenarytrial.bytes";
        public const TableType Type = TableType.TableMercenaryTrial;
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
                row.MapID = reader.ReadInt32();
                row.MonsterSpawnGroupID = reader.ReadInt32();
                row.MonsterLevel = reader.ReadInt32();
                row.TimeLimit = reader.ReadInt32();
                row.RequiredMerit = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
