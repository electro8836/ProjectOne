using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_FieldAltar
    {
        public class Row {
            public int ID { get; set; } = 0;
            public FieldAltarType AltarType { get; set; } = FieldAltarType.None;
            public Localization Name { get; set; } = Localization.None;
            public int RoomID { get; set; } = 0;
            public Currency ActivateCurrency { get; set; } = Currency.None;
            public float TimeLimit { get; set; } = 0f;
            public int[] SpawnGroupIDs { get; set; } = Array.Empty<int>();
            public int TargetSpawnGroupID { get; set; } = 0;
            public int MaxAlive { get; set; } = 0;
            public float RefillSeconds { get; set; } = 0f;
            public float BonusRewardCap { get; set; } = 0f;
        }

        public const string Filename = "edt_fieldaltar.bytes";
        public const TableType Type = TableType.TableFieldAltar;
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
                row.AltarType = (FieldAltarType)reader.ReadInt32();
                row.Name = (Localization)reader.ReadInt32();
                row.RoomID = reader.ReadInt32();
                row.ActivateCurrency = (Currency)reader.ReadInt32();
                row.TimeLimit = reader.ReadSingle();
                { int _n = reader.ReadInt32(); row.SpawnGroupIDs = new int[_n]; for(int _i=0;_i<_n;_i++) row.SpawnGroupIDs[_i] = reader.ReadInt32(); }
                row.TargetSpawnGroupID = reader.ReadInt32();
                row.MaxAlive = reader.ReadInt32();
                row.RefillSeconds = reader.ReadSingle();
                row.BonusRewardCap = reader.ReadSingle();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
