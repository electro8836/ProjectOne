using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_ChallengeWave
    {
        public class Row {
            public int ID { get; set; } = 0;
            public int ChallengeID { get; set; } = 0;
            public int StartWave { get; set; } = 0;
            public int EndWave { get; set; } = 0;
            public int SpawnGroupID { get; set; } = 0;
        }

        public const string Filename = "edt_challengewave.bytes";
        public const TableType Type = TableType.TableChallengeWave;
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
                row.ChallengeID = reader.ReadInt32();
                row.StartWave = reader.ReadInt32();
                row.EndWave = reader.ReadInt32();
                row.SpawnGroupID = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
