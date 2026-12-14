using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_Quest
    {
        public class Row {
            public int ID { get; set; } = 0;
            public Localization Name { get; set; } = Localization.None;
            public Localization Desc { get; set; } = Localization.None;
            public QuestCompleteType CompleteType { get; set; } = QuestCompleteType.None;
            public QuestTargetType QuestTargetType { get; set; } = QuestTargetType.None;
            public string QuestParam_1 { get; set; } = string.Empty;
            public string QuestParam_2 { get; set; } = string.Empty;
            public UnlockContent UnlockContent { get; set; } = UnlockContent.None;
            public int RewardGroupID { get; set; } = 0;
        }

        public const string Filename = "edt_quest.bytes";
        public const TableType Type = TableType.TableQuest;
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
                row.Name = (Localization)reader.ReadInt32();
                row.Desc = (Localization)reader.ReadInt32();
                row.CompleteType = (QuestCompleteType)reader.ReadInt32();
                row.QuestTargetType = (QuestTargetType)reader.ReadInt32();
                row.QuestParam_1 = reader.ReadString();
                row.QuestParam_2 = reader.ReadString();
                row.UnlockContent = (UnlockContent)reader.ReadInt32();
                row.RewardGroupID = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
