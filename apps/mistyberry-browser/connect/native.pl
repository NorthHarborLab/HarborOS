#!/usr/bin/perl
# Single native message, no per-user configuration, desktop paths or URLs.
use strict;
use warnings;
use IO::Socket::UNIX;
alarm 4;
sub take {
    my ($n)=@_;
    my $buffer='';
    while (length($buffer) < $n) {
        read(STDIN, $buffer, $n-length($buffer), length($buffer)) or die;
    }
    return $buffer;
}
my $n=unpack('V',take(4));
die if $n > 80;
my ($action) = take($n) =~ /^\{\s*"action"\s*:\s*"(status|takeover)"\s*\}$/;
die unless $action;
if ($action eq 'status') {
    open my $ready, '>', '/tmp/mistyberry-connect-ready' or die;
    close $ready;
}
my $state='personal';
if (($ENV{MISTYBERRY_DESKTOP_MODE} // '') eq 'collaboration') {
    my $s=IO::Socket::UNIX->new(Type=>SOCK_STREAM,Peer=>'/sandbox/connect.sock') or die;
    $s->send($action eq 'takeover' ? 'T' : 'S');
    $s->recv(my $answer,1);
    die unless $answer eq 'P' || $answer eq 'C';
    $state=$answer eq 'P' ? 'paused' : 'collaboration';
}
my $out='{"state":"'.$state.'"}';
print pack('V',length($out)), $out;
