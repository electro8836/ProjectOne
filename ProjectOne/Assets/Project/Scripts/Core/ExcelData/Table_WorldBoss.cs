using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_WorldBoss
    {
        public class Row {
            public int ID { get; set; } = 0;
            public int WorldID { get; set; } = 0;
            public int Order { get; set; } = 0;
            public int MonsterID { get; set; } = 0;
            public Localization Name { get; set; } = Localization.None;
            public Localization Desc { get; set; } = Localization.None;
            public Localization Pattern { get; set; } = Localization.None;
            public Localization Tip { get; set; } = Localization.None;
            public string Portrait { get; set; } = string.Empty;
            public int RecommendedPower { get; set; } = 0;
            public int MapID { get; set; } = 0;
            public int MonsterLevel { get; set; } = 0;
            public int FixedRewardGroupID { get; set; } = 0;
            public int BulkRewardGroupID { get; set; } = 0;
            public int ProductRewardGroupID { get; set; } = 0;
            public int FirstKillRewardGroupID { get; set; } = 0;
            public int TimeLimit { get; set; } = 0;
            public int RepeatRewardGroupID { get; set; } = 0;
            public int ChestRewardGroupID { get; set; } = 0;
            public int NormalKillRewardGroupID { get; set; } = 0;
            public int EliteKillRewardGroupID { get; set; } = 0;
            public int NormalKillExp { get; set; } = 0;
            public int EliteKillExp { get; set; } = 0;
        }

        public const string Filename = "edt_worldboss.bytes";
        public const TableType Type = TableType.TableWorldBoss;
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
                row.WorldID = reader.ReadInt32();
                row.Order = reader.ReadInt32();
                row.MonsterID = reader.ReadInt32();
                row.Name = (Localization)reader.ReadInt32();
                row.Desc = (Localization)reader.ReadInt32();
                row.Pattern = (Localization)reader.ReadInt32();
                row.Tip = (Localization)reader.ReadInt32();
                row.Portrait = reader.ReadString();
                row.RecommendedPower = reader.ReadInt32();
                row.MapID = reader.ReadInt32();
                row.MonsterLevel = reader.ReadInt32();
                row.FixedRewardGroupID = reader.ReadInt32();
                row.BulkRewardGroupID = reader.ReadInt32();
                row.ProductRewardGroupID = reader.ReadInt32();
                row.FirstKillRewardGroupID = reader.ReadInt32();
                row.TimeLimit = reader.ReadInt32();
                row.RepeatRewardGroupID = reader.ReadInt32();
                row.ChestRewardGroupID = reader.ReadInt32();
                row.NormalKillRewardGroupID = reader.ReadInt32();
                row.EliteKillRewardGroupID = reader.ReadInt32();
                row.NormalKillExp = reader.ReadInt32();
                row.EliteKillExp = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
