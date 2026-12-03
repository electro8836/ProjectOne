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
            public string[] ChunkPrefabs { get; set; } = Array.Empty<string>();
            public int[] NormalSpawnGroupIDs { get; set; } = Array.Empty<int>();
            public int[] EliteSpawnGroupIDs { get; set; } = Array.Empty<int>();
            public int ElitePackChance { get; set; } = 0;
            public int ChestRewardGroupID { get; set; } = 0;
            public int ChestGauge { get; set; } = 0;
            public Buff AltarBuff { get; set; } = Buff.None;
            public string GateArenaPrefab { get; set; } = string.Empty;
            public int GateSpawnGroupID { get; set; } = 0;
            public int GateRewardGroupID { get; set; } = 0;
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
                { int _n = reader.ReadInt32(); row.ChunkPrefabs = new string[_n]; for(int _i=0;_i<_n;_i++) row.ChunkPrefabs[_i] = reader.ReadString(); }
                { int _n = reader.ReadInt32(); row.NormalSpawnGroupIDs = new int[_n]; for(int _i=0;_i<_n;_i++) row.NormalSpawnGroupIDs[_i] = reader.ReadInt32(); }
                { int _n = reader.ReadInt32(); row.EliteSpawnGroupIDs = new int[_n]; for(int _i=0;_i<_n;_i++) row.EliteSpawnGroupIDs[_i] = reader.ReadInt32(); }
                row.ElitePackChance = reader.ReadInt32();
                row.ChestRewardGroupID = reader.ReadInt32();
                row.ChestGauge = reader.ReadInt32();
                row.AltarBuff = (Buff)reader.ReadInt32();
                row.GateArenaPrefab = reader.ReadString();
                row.GateSpawnGroupID = reader.ReadInt32();
                row.GateRewardGroupID = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
