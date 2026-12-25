using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_FieldRoom
    {
        public class Row {
            public int ID { get; set; } = 0;
            public int FieldID { get; set; } = 0;
            public Localization Name { get; set; } = Localization.None;
            public int X { get; set; } = 0;
            public int Y { get; set; } = 0;
            public int Doors { get; set; } = 0;
            public FieldRoomType RoomType { get; set; } = FieldRoomType.None;
            public string Prefab { get; set; } = string.Empty;
            public int MonsterLevel { get; set; } = 0;
            public int[] NormalSpawnGroupIDs { get; set; } = Array.Empty<int>();
            public int[] EliteSpawnGroupIDs { get; set; } = Array.Empty<int>();
            public int EliteChance { get; set; } = 0;
            public int MaxAlive { get; set; } = 0;
            public float RefillSeconds { get; set; } = 0f;
            public int ClearKillCount { get; set; } = 0;
            public int GaugeMax { get; set; } = 0;
            public int NormalGauge { get; set; } = 0;
            public int EliteGauge { get; set; } = 0;
            public int EncounterID { get; set; } = 0;
            public int FirstRewardGroupID { get; set; } = 0;
            public int BoundRewardGroupID { get; set; } = 0;
            public int RecommendedPower { get; set; } = 0;
            public int OfflineKillsPerHour { get; set; } = 0;
            public int MapX { get; set; } = 0;
            public int MapY { get; set; } = 0;
        }

        public const string Filename = "edt_fieldroom.bytes";
        public const TableType Type = TableType.TableFieldRoom;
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
                row.FieldID = reader.ReadInt32();
                row.Name = (Localization)reader.ReadInt32();
                row.X = reader.ReadInt32();
                row.Y = reader.ReadInt32();
                row.Doors = reader.ReadInt32();
                row.RoomType = (FieldRoomType)reader.ReadInt32();
                row.Prefab = reader.ReadString();
                row.MonsterLevel = reader.ReadInt32();
                { int _n = reader.ReadInt32(); row.NormalSpawnGroupIDs = new int[_n]; for(int _i=0;_i<_n;_i++) row.NormalSpawnGroupIDs[_i] = reader.ReadInt32(); }
                { int _n = reader.ReadInt32(); row.EliteSpawnGroupIDs = new int[_n]; for(int _i=0;_i<_n;_i++) row.EliteSpawnGroupIDs[_i] = reader.ReadInt32(); }
                row.EliteChance = reader.ReadInt32();
                row.MaxAlive = reader.ReadInt32();
                row.RefillSeconds = reader.ReadSingle();
                row.ClearKillCount = reader.ReadInt32();
                row.GaugeMax = reader.ReadInt32();
                row.NormalGauge = reader.ReadInt32();
                row.EliteGauge = reader.ReadInt32();
                row.EncounterID = reader.ReadInt32();
                row.FirstRewardGroupID = reader.ReadInt32();
                row.BoundRewardGroupID = reader.ReadInt32();
                row.RecommendedPower = reader.ReadInt32();
                row.OfflineKillsPerHour = reader.ReadInt32();
                row.MapX = reader.ReadInt32();
                row.MapY = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
