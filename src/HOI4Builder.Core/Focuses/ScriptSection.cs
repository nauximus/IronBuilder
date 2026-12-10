using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Focuses;

// One script block that is edited as rows and text: a focus's reward, a decision's requirements,
// an event option's effects. Get and Set reach the block wherever its owner keeps it; a draft is
// text that does not parse yet, kept with the owner but not exported.
public sealed record ScriptSection(
    string Key,
    Func<string> Owner,
    IReadOnlyList<ScriptRowType> Types,
    Func<PdxBlock?> Get,
    Func<PdxBlock?, string, IEditCommand> Set,
    Func<string?> Draft,
    Func<string?, string, IEditCommand> SetDraft);
