cask "winislands" do
  version "3.2.5"

  on_arm do
    sha256 "f21b0524e970f7d273bea6756b078bba46cc2b0b72246b37f7ea3b9517a7db29"
    url "https://github.com/JudeKwong/WinIslands/releases/download/v#{version}/WinIslands-#{version}-for-MacOS-Apple-Silicon.dmg"
  end

  on_intel do
    sha256 "132b6bf06d517161537b63ded05753b51d6549523175b9fcc39124b79f8a39cc"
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
