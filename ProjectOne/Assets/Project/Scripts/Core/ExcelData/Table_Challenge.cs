using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_Challenge
    {
        public class Row {
            public int ID { get; set; } = 0;
            public Dungeon Dungeon { get; set; } = Dungeon.None;
            public Localization Rule { get; set; } = Localization.None;
            public int MapID { get; set; } = 0;
            public int TimeLimit { get; set; } = 0;
            public int DailyCount { get; set; } = 0;
            public int PassBonusCount { get; set; } = 0;
            public int SweepPermille { get; set; } = 0;
            public float JackpotChance { get; set; } = 0f;
            public int WaveCount { get; set; } = 0;
            public float NextWaveRemainRatio { get; set; } = 0f;
            public float NextWaveSeconds { get; set; } = 0f;
            public int MaxAlive { get; set; } = 0;
        }

        public const string Filename = "edt_challenge.bytes";
        public const TableType Type = TableType.TableChallenge;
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
                row.Dungeon = (Dungeon)reader.ReadInt32();
                row.Rule = (Localization)reader.ReadInt32();
                row.MapID = reader.ReadInt32();
                row.TimeLimit = reader.ReadInt32();
                row.DailyCount = reader.ReadInt32();
                row.PassBonusCount = reader.ReadInt32();
                row.SweepPermille = reader.ReadInt32();
                row.JackpotChance = reader.ReadSingle();
                row.WaveCount = reader.ReadInt32();
                row.NextWaveRemainRatio = reader.ReadSingle();
                row.NextWaveSeconds = reader.ReadSingle();
                row.MaxAlive = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
