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
            public string Name { get; set; } = string.Empty;
            public string Desc { get; set; } = string.Empty;
            public string Pattern { get; set; } = string.Empty;
            public string Tip { get; set; } = string.Empty;
            public string Portrait { get; set; } = string.Empty;
            public int RecommendedPower { get; set; } = 0;
            public int MapID { get; set; } = 0;
            public int MonsterLevel { get; set; } = 0;
            public int FixedRewardGroupID { get; set; } = 0;
            public int BulkRewardGroupID { get; set; } = 0;
            public int ProductRewardGroupID { get; set; } = 0;
            public int FirstKillRewardGroupID { get; set; } = 0;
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
                row.Name = reader.ReadString();
                row.Desc = reader.ReadString();
                row.Pattern = reader.ReadString();
                row.Tip = reader.ReadString();
                row.Portrait = reader.ReadString();
                row.RecommendedPower = reader.ReadInt32();
                row.MapID = reader.ReadInt32();
                row.MonsterLevel = reader.ReadInt32();
                row.FixedRewardGroupID = reader.ReadInt32();
                row.BulkRewardGroupID = reader.ReadInt32();
                row.ProductRewardGroupID = reader.ReadInt32();
                row.FirstKillRewardGroupID = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
