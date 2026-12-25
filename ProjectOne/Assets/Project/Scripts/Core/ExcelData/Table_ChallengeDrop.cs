using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_ChallengeDrop
    {
        public class Row {
            public int ID { get; set; } = 0;
            public int ChallengeID { get; set; } = 0;
            public int MonsterID { get; set; } = 0;
            public RewardType RewardType { get; set; } = RewardType.None;
            public string TargetID { get; set; } = string.Empty;
            public float BigChance { get; set; } = 0f;
            public int BigMin { get; set; } = 0;
            public int BigMax { get; set; } = 0;
            public float NormalChance { get; set; } = 0f;
            public int NormalMin { get; set; } = 0;
            public int NormalMax { get; set; } = 0;
        }

        public const string Filename = "edt_challengedrop.bytes";
        public const TableType Type = TableType.TableChallengeDrop;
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
                row.MonsterID = reader.ReadInt32();
                row.RewardType = (RewardType)reader.ReadInt32();
                row.TargetID = reader.ReadString();
                row.BigChance = reader.ReadSingle();
                row.BigMin = reader.ReadInt32();
                row.BigMax = reader.ReadInt32();
                row.NormalChance = reader.ReadSingle();
                row.NormalMin = reader.ReadInt32();
                row.NormalMax = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
