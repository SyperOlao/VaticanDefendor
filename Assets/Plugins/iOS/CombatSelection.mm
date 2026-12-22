#import <UIKit/UIKit.h>

extern "C" void VaticanSelectionTick()
{
    static UISelectionFeedbackGenerator *feedback = [[UISelectionFeedbackGenerator alloc] init];
    [feedback selectionChanged];
    [feedback prepare];
}
