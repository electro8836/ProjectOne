using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_Field
    {
        public class Row {
            public int ID { get; set; } = 0;
            public int WorldID { get; set; } = 0;
            public int Order { get; set; } = 0;
            public string Name { get; set; } = string.Empty;
            public string[] RoomPrefabs { get; set; } = Array.Empty<string>();
            public int MonsterLevel { get; set; } = 0;
            public int[] NormalSpawnGroupIDs { get; set; } = Array.Empty<int>();
            public int[] EliteSpawnGroupIDs { get; set; } = Array.Empty<int>();
            public int NormalRewardGroupID { get; set; } = 0;
            public int EliteRewardGroupID { get; set; } = 0;
            public string BossRoomPrefab { get; set; } = string.Empty;
            public int BossSpawnGroupID { get; set; } = 0;
            public int BossRewardGroupID { get; set; } = 0;
            public int SummonPerNormalKill { get; set; } = 0;
            public int SummonPerEliteKill { get; set; } = 0;
        }

        public const string Filename = "edt_field.bytes";
        public const TableType Type = TableType.TableField;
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
                row.Name = reader.ReadString();
                { int _n = reader.ReadInt32(); row.RoomPrefabs = new string[_n]; for(int _i=0;_i<_n;_i++) row.RoomPrefabs[_i] = reader.ReadString(); }
                row.MonsterLevel = reader.ReadInt32();
                { int _n = reader.ReadInt32(); row.NormalSpawnGroupIDs = new int[_n]; for(int _i=0;_i<_n;_i++) row.NormalSpawnGroupIDs[_i] = reader.ReadInt32(); }
                { int _n = reader.ReadInt32(); row.EliteSpawnGroupIDs = new int[_n]; for(int _i=0;_i<_n;_i++) row.EliteSpawnGroupIDs[_i] = reader.ReadInt32(); }
                row.NormalRewardGroupID = reader.ReadInt32();
                row.EliteRewardGroupID = reader.ReadInt32();
                row.BossRoomPrefab = reader.ReadString();
                row.BossSpawnGroupID = reader.ReadInt32();
                row.BossRewardGroupID = reader.ReadInt32();
                row.SummonPerNormalKill = reader.ReadInt32();
                row.SummonPerEliteKill = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
