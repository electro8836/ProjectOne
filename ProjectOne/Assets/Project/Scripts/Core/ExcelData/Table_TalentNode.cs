using System;
using System.Collections.Generic;
using System.IO;

namespace EDT {

    public static class Table_TalentNode
    {
        public class Row {
            public int ID { get; set; } = 0;
            public Localization Name { get; set; } = Localization.None;
            public Localization Desc { get; set; } = Localization.None;
            public string Icon { get; set; } = string.Empty;
            public TalentBoard Board { get; set; } = TalentBoard.None;
            public TalentDirection Direction { get; set; } = TalentDirection.None;
            public EngraveLine Line { get; set; } = EngraveLine.None;
            public int LineTier { get; set; } = 0;
            public TalentNodeType NodeType { get; set; } = TalentNodeType.None;
            public float PosX { get; set; } = 0f;
            public float PosY { get; set; } = 0f;
            public int[] PrevNodeIDs { get; set; } = Array.Empty<int>();
            public int ExclusiveGroup { get; set; } = 0;
            public int Cost { get; set; } = 0;
            public Option Opt_ID { get; set; } = Option.None;
            public float Opt_Val { get; set; } = 0f;
            public Skill SkillID { get; set; } = Skill.None;
            public TalentRuleType RuleType { get; set; } = TalentRuleType.None;
            public float RuleVal_1 { get; set; } = 0f;
            public float RuleVal_2 { get; set; } = 0f;
            public float RuleVal_3 { get; set; } = 0f;
            public int BattlePower { get; set; } = 0;
        }

        public const string Filename = "edt_talentnode.bytes";
        public const TableType Type = TableType.TableTalentNode;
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
                row.Icon = reader.ReadString();
                row.Board = (TalentBoard)reader.ReadInt32();
                row.Direction = (TalentDirection)reader.ReadInt32();
                row.Line = (EngraveLine)reader.ReadInt32();
                row.LineTier = reader.ReadInt32();
                row.NodeType = (TalentNodeType)reader.ReadInt32();
                row.PosX = reader.ReadSingle();
                row.PosY = reader.ReadSingle();
                { int _n = reader.ReadInt32(); row.PrevNodeIDs = new int[_n]; for(int _i=0;_i<_n;_i++) row.PrevNodeIDs[_i] = reader.ReadInt32(); }
                row.ExclusiveGroup = reader.ReadInt32();
                row.Cost = reader.ReadInt32();
                row.Opt_ID = (Option)reader.ReadInt32();
                row.Opt_Val = reader.ReadSingle();
                row.SkillID = (Skill)reader.ReadInt32();
                row.RuleType = (TalentRuleType)reader.ReadInt32();
                row.RuleVal_1 = reader.ReadSingle();
                row.RuleVal_2 = reader.ReadSingle();
                row.RuleVal_3 = reader.ReadSingle();
                row.BattlePower = reader.ReadInt32();
                _all.Add( row.ID, row );
            } catch( Exception e ) {
                error = string.Format( "EDT Binary parsing error - Message:{0}, File:{1}", e.Message, Filename );
                return false;
            }
            return true;
        }
    }
}
