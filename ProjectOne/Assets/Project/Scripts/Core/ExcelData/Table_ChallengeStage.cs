using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_ChallengeStage
    {
        public class Row {
            public int ID { get; set; } = 0;
            public int ChallengeID { get; set; } = 0;
            public int Stage { get; set; } = 0;
            public int MonsterLevel { get; set; } = 0;
            public int TargetCount { get; set; } = 0;
            public int SpawnGroupID { get; set; } = 0;
            public int[] OreCounts { get; set; } = Array.Empty<int>();
            public int RewardPermille { get; set; } = 0;
            public int RecommendedPower { get; set; } = 0;
        }

        public const string Filename = "edt_challengestage.bytes";
        public const TableType Type = TableType.TableChallengeStage;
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
                row.Stage = reader.ReadInt32();
                row.MonsterLevel = reader.ReadInt32();
                row.TargetCount = reader.ReadInt32();
                row.SpawnGroupID = reader.ReadInt32();
                { int _n = reader.ReadInt32(); row.OreCounts = new int[_n]; for(int _i=0;_i<_n;_i++) row.OreCounts[_i] = reader.ReadInt32(); }
                row.RewardPermille = reader.ReadInt32();
                row.RecommendedPower = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
