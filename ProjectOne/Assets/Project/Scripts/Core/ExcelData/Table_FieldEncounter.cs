using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_FieldEncounter
    {
        public class Row {
            public int ID { get; set; } = 0;
            public FieldEncounterType Type { get; set; } = FieldEncounterType.None;
            public int[] SpawnGroupIDs { get; set; } = Array.Empty<int>();
            public float TimeLimit { get; set; } = 0f;
        }

        public const string Filename = "edt_fieldencounter.bytes";
        public const TableType Type = TableType.TableFieldEncounter;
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
                row.Type = (FieldEncounterType)reader.ReadInt32();
                { int _n = reader.ReadInt32(); row.SpawnGroupIDs = new int[_n]; for(int _i=0;_i<_n;_i++) row.SpawnGroupIDs[_i] = reader.ReadInt32(); }
                row.TimeLimit = reader.ReadSingle();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
