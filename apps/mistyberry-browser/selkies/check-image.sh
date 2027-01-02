#!/bin/bash
set -euo pipefail
umask 007
export PULSE_SERVER=unix:/tmp/runtime/sound HOME=/tmp/home XDG_RUNTIME_DIR=/tmp/runtime
# Validate the actual fontconfig choices, including glyph coverage, under the same locale.
echo 'Checking fonts and installed locales'
for locale in zh_CN zh_TW en_GB en_US; do
  [[ $(LC_ALL="$locale.UTF-8" locale charmap 2>/dev/null) == UTF-8 ]]
done
family() { fc-match -f '%{family[0]}' "$1"; }
sans=$(family sans-serif:lang=en)
serif=$(family serif:lang=en)
mono=$(family monospace:lang=en)
[[ -n "$sans" && -n "$serif" && -n "$mono" && "$sans" != "$serif" && "$sans" != "$mono" && "$serif" != "$mono" ]]
[[ $(family sans-serif:lang=zh-cn:charset=4e2d) == 'Noto Sans CJK SC' ]]
[[ $(family serif:lang=zh-cn:charset=4e2d) == 'Noto Serif CJK SC' ]]
[[ $(family emoji:charset=1f600) == 'Noto Color Emoji' ]]
[[ $(family 'Noto Sans Symbols2') == 'Noto Sans Symbols2' ]]
echo "Fonts: $sans / $serif / $mono / CJK / Emoji / Symbols"
export HB_CHROME_VERSION=$(dpkg-query -W -f='${Version}' google-chrome-stable)
[[ "$HB_CHROME_VERSION" =~ ^[0-9]+(\.[0-9]+){3}-[0-9]+$ ]]
mkdir -p /sandbox/{profile,downloads,uploads}
# A closed, private socket marks the session as present. No outbound connection is served.
perl -MIO::Socket::UNIX -e 'IO::Socket::UNIX->new(Type=>SOCK_STREAM,Local=>"/sandbox/egress-proxy.sock") or die $!'
cleanup() {
  local rc=$?
  trap - EXIT
  if ((rc != 0)); then
    echo "自检失败，退出码 $rc" >&2
    if [[ -f /tmp/session.log ]]; then
      grep -vE 'dbus/|system_bus_socket|Failed to connect to the bus|authkey.c:' /tmp/session.log | tail -45 >&2 || true
    fi
  fi
  if [[ -n "${desktop:-}" ]]; then kill -TERM "$desktop" 2>/dev/null || true; fi
  exit "$rc"
}
trap cleanup EXIT
echo '启动实际容器入口，检查 Xvfb、Selkies、音频和 Chrome'
/usr/local/bin/entrypoint.sh 960 600 >/tmp/session.log 2>&1 &
desktop=$!
for i in {1..450}; do
  if [[ -S /sandbox/cdp.sock && -S /sandbox/selkies.sock && -S /tmp/.X11-unix/X99 ]]; then break; fi
  kill -0 "$desktop" || exit 1
  sleep 0.1
done
test -S /sandbox/selkies.sock && test -S /sandbox/cdp.sock && test -S /tmp/.X11-unix/X99 || exit 1
pactl list short sources | grep -F 'output.monitor'
echo '通过会话管道附加 Chrome 标签页并验证网页截图'
timeout -k 3s 60s perl -MIO::Socket::UNIX <<'PERL'
use strict;
use warnings;
$|=1;
my $sock=IO::Socket::UNIX->new(Type=>SOCK_STREAM,Peer=>"/sandbox/cdp.sock") or die "CDP connect: $!";
$sock->autoflush(1);
my $id=0;
sub call {
  my ($method,$params,$session)=@_;
  ++$id;
  my $extra=$session ? qq(,"sessionId":"$session") : '';
  print $sock qq({"id":$id,"method":"$method","params":$params$extra}) . "\0" or die "CDP write: $!";
  local $/="\0";
  while (my $reply=<$sock>) {
    next unless $reply =~ /"id":$id[,}]/;
    die "$method failed: ".substr($reply,0,190) if $reply =~ /"error":/;
    return $reply;
  }
  die "$method: Chrome closed the pipe";
}
my $target;
for (1..40) {
  my $tabs=call("Target.getTargets","{}");
  for my $item (split /\}\s*,\s*\{/, $tabs) {
    if ($item =~ /"type":"page"/ && $item =~ /"targetId":"([a-zA-Z0-9-]+)"/) { $target=$1; last; }
  }
  last if $target;
  select undef,undef,undef,0.2;
}
die "No initial tab" unless $target;
my $attach=call("Target.attachToTarget",qq({"targetId":"$target","flatten":true}));
my ($sid)=$attach =~ /"sessionId":"([a-zA-Z0-9-]+)"/;
die "No CDP session" unless $sid;
print "Chrome CDP attached\n";
my $shot=call("Page.captureScreenshot",'{"format":"png"}',$sid);
die "No PNG frame" unless $shot =~ /"data":"iVBORw0KGgo/;
print "Chrome PNG received\n";
# This runs only in the disposable offline about:blank tab. Report capabilities, never identifiers.
my $js=<<'JS';
(async () => {
  const gl = !!document.createElement('canvas').getContext('webgl');
  const video = {contentType:'video/mp4; codecs="avc1.42E01E"', width:1280,height:720,bitrate:2500000,framerate:30};
  const h264 = !!document.createElement('video').canPlayType(video.contentType);
  let efficient = 'unknown';
  try {
    const result = await navigator.mediaCapabilities.decodingInfo({type:'file', video});
    if (result.supported) efficient = result.powerEfficient ? 'yes' : 'no';
  } catch {}
  return [gl ? 'yes' : 'no', h264 ? 'yes' : 'no', efficient].join('/');
})()
JS
$js =~ s/\n/ /g;
$js =~ s/"/\\"/g;
my $probe=call('Runtime.evaluate',qq({"expression":"$js","awaitPromise":true,"returnByValue":true}),$sid);
my ($flags)=$probe =~ m{"value":"((?:yes|no)/(?:yes|no)/(?:yes|no|unknown))"};
die 'No media probe result' unless $flags;
print "HB_PROBE/$ENV{HB_CHROME_VERSION}/$flags\n";
PERL
# The native host is invoked only by the signed, policy-installed extension.
for i in {1..200}; do
  if [[ -f /tmp/mistyberry-connect-ready ]]; then exit 0; fi
  kill -0 "$desktop" || exit 1
  sleep 0.1
done
echo 'MistyBerry Connect did not start' >&2
exit 1
