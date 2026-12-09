// Keep only current channel members and aggregate counters. Never retain PCM.
export class VoiceMeters {
  members = new Map();
  frames = 0;
  peakConcurrent = 0;

  join(id, profile) {
    const member = this.members.get(id);
    if (member) Object.assign(member, profile);
    else this.members.set(id, { ...profile, active: false, frames: 0, rms: 0 });
  }

  speaking(id, active) {
    const member = this.members.get(id);
    if (member) member.active = active;
  }

  receive(id, pcm) {
    const member = this.members.get(id);
    if (!member || !pcm.length || pcm.length % 4) return;
    let energy = 0;
    for (let i = 0; i < pcm.length; i += 2) {
      const sample = pcm.readInt16LE(i) / 32768;
      energy += sample * sample;
    }
    member.rms = Math.sqrt(energy / (pcm.length / 2));
    member.frames++;
    this.frames++;
    const active = [...this.members.values()].filter(m => m.active && m.frames > 0);
    this.peakConcurrent = Math.max(this.peakConcurrent, active.length);
  }

  summary() {
    const members = [...this.members.values()];
    return {
      participants: members.length,
      speaking: members.filter(m => m.active).length,
      decodedUsersPresent: members.filter(m => m.frames > 0).length,
      decodedPackets: this.frames,
      peakConcurrentSpeakingWithDecodedHistory: this.peakConcurrent
    };
  }
}
