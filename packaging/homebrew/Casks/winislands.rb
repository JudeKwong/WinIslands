cask "winislands" do
  version "3.2.4"

  on_arm do
    sha256 "8e1ba2b0dd1ca88e44dd4893983eb8e1a98f6520b2c22efd5f481347e5a23f00"
    url "https://github.com/JudeKwong/WinIslands/releases/download/v#{version}/WinIslands-#{version}-for-MacOS-Apple-Silicon.dmg"
  end

  on_intel do
    sha256 "cd16c8b38eabc50d5aff5a0cf50117fd66f918905fd2da6e3e8b2f65d3f9946e"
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
