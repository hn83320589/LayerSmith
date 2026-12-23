namespace LayerSmith.Core;

/// <summary>由使用者的檔案或設定造成的錯誤；訊息可直接顯示給使用者。</summary>
public class UserInputException(string message) : Exception(message);
