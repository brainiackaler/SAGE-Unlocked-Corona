// The upstream clock can be smaller than the expiry delay on the first frames.
// RA3 treats the result as unsigned. Saturate at zero in the existing 16-byte slot.
static partial class Program
{
    static byte[] MakeParticleExpiryStub(uint stub, uint time, uint slackMs)
    {
        var clock = new Asm(stub);
        clock.E(0xA1); clock.D(time);
        clock.E(0x2D); clock.D(slackMs);
        clock.E(0x73, 2);   // no borrow: skip the two-byte clear
        clock.E(0x33, 0xC0);
        clock.E(0xC3);
        return clock.Done(0x10);
    }
}
