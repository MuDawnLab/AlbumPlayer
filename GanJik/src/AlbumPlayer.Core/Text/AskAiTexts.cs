namespace AlbumPlayer.Core;

/// <summary>The words of [Ask my AI].</summary>
public static class AskAiTexts {
    public static readonly LocalText Ask = new("내 AI에게 물어보기", "Ask my AI");
    public static readonly LocalText Tip = new("앱의 조작법과 설정, 지금 쓰는 키를 정리한 글을 복사해요. ChatGPT 같은 AI에 붙여 넣고 물어보면 돼요.",
        "Copies a text about how to use the app, its settings and the keys you use now. Paste it into an AI such as ChatGPT and ask.");
    public static readonly LocalText About = new(
        "누르면 앱의 조작법과 설정, 지금 쓰는 키를 정리한 글이 복사돼요. ChatGPT 같은 AI에 붙여 넣고 ‘썸네일은 어떻게 만들어?’처럼 물어보면 돼요. 파일·폴더 이름, 태그, 드라이브와 컴퓨터 이름은 들어가지 않고, 인터넷으로 보내는 것도 없어요.",
        "Click it and a text about how to use the app, its settings and the keys you use now is copied. Paste it into an AI such as ChatGPT and ask, for example, ‘How do I make a thumbnail?’. No file or folder names, tags, drive or computer names go in, and nothing is sent over the internet.");
    /// <summary>The same card while an AI is connected: the question is asked inside the app.</summary>
    public static readonly LocalText AboutConnected = new(
        "AI가 연결되어 있어요. 아래 칸에 ‘동영상 자르고 붙이는 거 어떻게 해?’처럼 적고 [AI에게 바로 물어보기]를 누르면 앱 안에서 바로 답이 와요. 설정을 바꾸자는 답이 오면 [제안 적용하기]를 눌렀을 때만 바뀌어요. 질문 한 번마다 연결한 AI의 사용량이 들어요. 다른 AI에 붙여 넣고 싶으면 [사용법 복사하기]를 누르세요.",
        "Your AI is connected. Type something like ‘How do I cut and join videos?’ in the box below and click [Ask AI directly]: the answer comes right here in the app. If it suggests changing settings, nothing changes until you click [Apply suggestions]. Each question uses some of your connected AI's usage. To paste the guide into another AI instead, click [Copy guide].");
    public static readonly LocalText Copied =new("복사했어요. 쓰시는 AI에 붙여 넣고 물어보세요.", "Copied. Paste it into the AI you use and ask.");
    public static readonly LocalText NotCopied = new("복사하지 못했어요. [파일로 저장(.md)]으로 저장해서 AI에 올려 보세요.", "It could not be copied. Save it with [Save as a file (.md)] and give the file to your AI.");
    public static readonly LocalText WhatGoes = new("무엇이 들어가나요", "What goes in");
    public static readonly LocalText SaveFile = new("파일로 저장(.md)", "Save as a file (.md)");
    public static readonly LocalText Saved = new("저장했어요", "Saved");
    public static readonly LocalText WindowTitle = new("내 AI에게 주는 글", "What your AI gets");
}
