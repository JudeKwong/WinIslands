cask "winislands" do
  version "3.2.2"

  on_arm do
    sha256 "db3ce0661f4bc04a1b44fc106db83a49f11d1f9115f920969b76ec691d95dcf7"
    url "https://github.com/JudeKwong/WinIslands/releases/download/v#{version}/WinIslands-#{version}-for-MacOS-Apple-Silicon.dmg"
  end

  on_intel do
    sha256 "da9caeb31d23ef2724501182331b04553546b919e1b219915bcb8085a9de9e61"
    url "https://github.com/JudeKwong/WinIslands/releases/download/v#{version}/WinIslands-#{version}-for-MacOS-Intel.dmg"
  end

  name "WinIslands"
  desc "Dynamic Island style desktop widget with media controls, lyrics and notifications"
  homepage "https://github.com/JudeKwong/WinIslands"

  livecheck do
    url :url
    strategy :github_latest
  end

  app "WinIslands.app"
end
