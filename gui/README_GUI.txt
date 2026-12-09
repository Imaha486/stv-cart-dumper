ST-V Cart Dumper GUI  v1.0（Windows 用・C# / .NET 10 / WinForms）
================================================================

吸い出し → ゲーム判別 → MAME 形式で書き出し、を 1 画面で行う Windows アプリです。
コマンドラインの stv_receive.py と同じプロトコル・同じ判定ロジックを C# に移植したものです。

■ ビルド（Visual Studio 2026）
  1. Visual Studio Installer で「.NET デスクトップ開発」ワークロードが入っていることを確認
  2. gui/StvDumperGUI.sln を開く
  3. 構成を Release にして「ビルド」→「ソリューションのビルド」
  4. StvDumperGUI\bin\Release\net10.0-windows\StvDumperGUI.exe ができます
  ※ NuGet パッケージは使っていないので、オフラインでもビルドできます
  ※ 1 ファイルにまとめたい場合（配布用）：
       dotnet publish StvDumperGUI -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
     → StvDumperGUI\bin\Release\net10.0-windows\win-x64\publish\StvDumperGUI.exe（実行には .NET 10 Desktop Runtime が必要）

■ 実行前の準備
  ・StvDumperGUI.exe と同じフォルダに MAME の stv.cpp を置く（無いと起動時にメッセージを出して終了します）
      https://github.com/mamedev/mame/blob/master/src/mame/sega/stv.cpp を Raw 表示 → stv.cpp で保存
  ・RP2040-Zero（stv_uart_bridge.uf2 書き込み済み）を USB 接続、ST-V には SA7 ファームの EPROM

■ 画面の流れ
  1. 吸い出し
     COM ポートを選んで「吸い出し開始」→ ST-V の電源 ON。
     進捗バー・KB/s・bad・経過秒を表示。完了すると exe と同じフォルダの temp\cs0.bin, cs1.bin, status.txt に保存し、
     自動で 2 の判別に進みます。「中止」しても途中結果は temp に残り、再度「吸い出し開始」で続きが埋まります。
     前回の temp を使い回すときは「temp の cs0/cs1 を読み込む」。
  2. ゲームの判別と書き出し
     stv.cpp の全セット（約 120）について各 ROM の CRC32 を照合し、一致数の多い順に並べます。
     ◎ = 全ファイル一致、○ = 一部一致。選ぶと ROM ごとの OK/NG と CRC、カートのヘッダ文字列を表示します
     （"SEGA ST-V" と読めれば読み取りは正常＝別リビジョンの可能性、文字化けなら読み取り不良）。
     「この名前で書き出し」で out\<セット名>\ に MAME のファイル名で保存。「ZIP も作る」で out\<セット名>.zip も作成
     （そのまま MAME / SSF に読ませられます）。
     315-5838 搭載カート（デカスリート等）は吸い出しの最後にチップ経由で読み直し、隠れていた末尾 16 バイトを
     自動で復元します（ログに「315-5838: あり … 末尾復元 3/3 区画」、経過は temp\chip_report.txt）。
     「315-5838 … 補完」のチェックは、チップが応答しなかったときの保険です。
  3. カスタム分割（玄人向け）
     開始アドレス（48MB 空間の 16 進。CS0 = 0x0000000〜、CS1 = 0x2000000〜）、サイズ、形式
     （16bit WORD_SWAP / 8bit 奇数側 / 8bit 偶数側 / RAW）、ファイル名を行に入れて「カスタム分割で書き出し」
     → out\custom\ に保存。「選択中セットの定義を表に入れる」で 2 の内容を雛形にできます。

■ ファイル構成
  StvDumperGUI.sln
  StvDumperGUI\StvDumperGUI.csproj
  StvDumperGUI\Program.cs       起動と stv.cpp の存在チェック
  StvDumperGUI\MainForm.cs      画面（コードのみ、デザイナ不使用）
  StvDumperGUI\MameDb.cs        stv.cpp の ROM_START / GAME( ) 解析
  StvDumperGUI\CartImage.cs     48MB イメージ、ROM 切り出し、315-5838 補完、判別（Identifier）
  StvDumperGUI\Chip5838.cs     315-5838 経由ダンプから対応表を作り、末尾 16 バイトを復元
  StvDumperGUI\Receiver.cs      受信プロトコル（STVD / STVT / STVE、チェックサム、周回補完）
  StvDumperGUI\Win32Serial.cs   Win32 API 直叩きのシリアル（NuGet 不要、1MB 受信バッファ）
  StvDumperGUI\Crc32.cs         CRC32

■ 動作確認について
  受信・解析・判別のロジックは、実際の吸い出しデータ（PC2 Vol.7 Spring の読み取り不良版、デカスリートの合成データ、
  48MB の擬似ストリーム）で検証済みです。画面部分（WinForms）は Windows でのビルド・実行が必要なので、
  初回は Visual Studio でビルドして動作を確認してください。
