using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_TalentTrait
    {
        public class Row {
            public int ID { get; set; } = 0;
            public TalentTraitType Trait { get; set; } = TalentTraitType.None;
            public Localization Name { get; set; } = Localization.None;
            public string Icon { get; set; } = string.Empty;
            public Option Opt_ID { get; set; } = Option.None;
            public float Opt_ValPerPoint { get; set; } = 0f;
            public int MaxPoint { get; set; } = 0;
        }

        public const string Filename = "edt_talenttrait.bytes";
        public const TableType Type = TableType.TableTalentTrait;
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
                row.Trait = (TalentTraitType)reader.ReadInt32();
                row.Name = (Localization)reader.ReadInt32();
                row.Icon = reader.ReadString();
                row.Opt_ID = (Option)reader.ReadInt32();
                row.Opt_ValPerPoint = reader.ReadSingle();
                row.MaxPoint = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
