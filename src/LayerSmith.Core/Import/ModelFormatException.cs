namespace LayerSmith.Core.Import;

/// <summary>模型檔內容有誤；訊息可直接顯示給使用者。</summary>
public sealed class ModelFormatException(string message) : UserInputException(message);
