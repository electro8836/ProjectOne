using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_RuneModule
    {
        public class Row {
            public int ID { get; set; } = 0;
            public int RuneID { get; set; } = 0;
            public AttackForm Form { get; set; } = AttackForm.None;
            public ModuleEffectType EffectType { get; set; } = ModuleEffectType.None;
            public float Value { get; set; } = 0f;
            public float PerLevel { get; set; } = 0f;
            public bool Scaled { get; set; } = false;
            public bool Awaken { get; set; } = false;
        }

        public const string Filename = "edt_runemodule.bytes";
        public const TableType Type = TableType.TableRuneModule;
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
                row.RuneID = reader.ReadInt32();
                row.Form = (AttackForm)reader.ReadInt32();
                row.EffectType = (ModuleEffectType)reader.ReadInt32();
                row.Value = reader.ReadSingle();
                row.PerLevel = reader.ReadSingle();
                row.Scaled = reader.ReadBoolean();
                row.Awaken = reader.ReadBoolean();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
