import { freeKitFor, getFoundingMembershipOffer } from '../../src/api/offers';
import type { ShippingAddressInput } from '../../src/api/orders';
import { Ionicons } from '@expo/vector-icons';
import { Stack, useFocusEffect, useLocalSearchParams, useRouter } from 'expo-router';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { BackHandler,
  Keyboard,
  type LayoutChangeEvent,
  Platform,
  Pressable,
  ScrollView,
  StyleSheet,
  Text,
  TextInput,
  View } from 'react-native';
import { appAlert } from '../../src/components/AppAlert';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { getCourse } from '../../src/api/courses';
import {
  completeMyEnrollment,
  getCoursePricing,
  getMyEnrollment,
  listMyEnrollments,
  type CoursePricing,
  type Enrollment,
} from '../../src/api/enrollments';
import { createOrder } from '../../src/api/orders';
import { validateStudentCode } from '../../src/api/offers';
import { getMyProfile, updateMyProfile } from '../../src/api/me';
import { verifyRazorpayPayment } from '../../src/api/payments';
import { ApiClientError } from '../../src/api/client';
import { useLearningCustomer, useShoppingSession } from '../../src/auth/SessionContext';
import { useCart } from '../../src/cart/CartContext';
import { cartLineKey } from '../../src/cart/types';
import {
  isUsableCustomerEmail,
  isValidName,
  normalizePhone,
  phoneFromCustomerLoginEmail,
  realCustomerName,
  sanitizeEmail,
} from '../../src/utils/validation';
import {
  RazorpayCheckoutModal,
  type RazorpayCheckoutPayload,
  type RazorpaySuccessPayload,
} from '../../src/components/RazorpayCheckoutModal';
import { UnlockLearnModal } from '../../src/components/UnlockLearnModal';
import { AppImage } from '../../src/components/AppImage';
import { BackButton } from '../../src/components/BackButton';
import { BrandWordmark } from '../../src/components/BrandWordmark';
import { LevelCurriculumCard } from '../../src/components/LevelCurriculumCard';
import { CourseLearningPath } from '../../src/components/CourseLearningPath';
import { LessonDurationBackfill } from '../../src/components/LessonDurationBackfill';
import { HeroGradient } from '../../src/components/HeroGradient';
import { ErrorView, LoadingView } from '../../src/components/StateViews';
import type { Course, CourseLesson } from '../../src/types';
import { colors, fonts, radii, shadows, spacing } from '../../src/theme';
import { buildShareUrl, shareLink } from '../../src/utils/share';
import {
  COURSE_TYPE_LABELS,
  formatCourseMeta,
  formatDuration,
  formatMoney,
} from '../../src/utils/format';
import { getCoursePathCursor, setCoursePathCursor } from '../../src/utils/coursePathProgress';
import { isLastLessonInCourse } from '../../src/utils/learnerJourney';
import { getCourseVideoProgress, type VideoProgress } from '../../src/api/videoProgress';
import { summarizeCourseProgress } from '../../src/utils/watchProgress';
import {
  getMainCourseWhatYouGetKey,
  isCompleteCollectionBundle,
  resolveCollectionOwnership,
} from '../../src/utils/mainCourses';
import { useI18n } from '../../src/i18n';

export default function CourseDetailScreen() {
  const { t } = useI18n();
  const { id } = useLocalSearchParams<{ id: string }>();
  const router = useRouter();
  const insets = useSafeAreaInsets();
  const { isAuthenticated, user } = useShoppingSession();
  const { profile: learningProfile, saveProfile: saveLearningProfile } = useLearningCustomer();
  const { addCourse, items: cartItems } = useCart();
  const [course, setCourse] = useState<Course | null>(null);
  const [pricing, setPricing] = useState<CoursePricing | null>(null);
  const [enrollment, setEnrollment] = useState<Enrollment | null>(null);
  const [collectionOwned, setCollectionOwned] = useState(false);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [unlockVisible, setUnlockVisible] = useState(false);
  const [unlockAutoSendCode, setUnlockAutoSendCode] = useState(false);
  const [pendingLesson, setPendingLesson] = useState<CourseLesson | null>(null);
  const [purchasing, setPurchasing] = useState(false);
  const [addingToCart, setAddingToCart] = useState(false);
  const [checkoutVisible, setCheckoutVisible] = useState(false);
  const [checkoutPayload, setCheckoutPayload] = useState<RazorpayCheckoutPayload | null>(null);
  const [pendingOrderId, setPendingOrderId] = useState<string | null>(null);
  const [banner, setBanner] = useState<string | null>(null);
  // Student code (bundle only): typed text, the code once the server accepted it, and its price.
  const [studentOpen, setStudentOpen] = useState(false);
  const [studentInput, setStudentInput] = useState('');
  const [studentChecking, setStudentChecking] = useState(false);
  const [studentError, setStudentError] = useState<string | null>(null);
  // The pay bar is pinned to the bottom, so lift it above the keyboard while typing a code. The screen may
  // already shrink for the keyboard on some Android setups; only the part it did not shrink by is added.
  const [keyboardHeight, setKeyboardHeight] = useState(0);
  const [screenHeight, setScreenHeight] = useState(0);
  const restingScreenHeight = useRef(0);
  const [appliedStudent, setAppliedStudent] = useState<{ code: string; price: number } | null>(null);
  const [pathCursorId, setPathCursorId] = useState<string | null>(null);
  // What the learner has really watched in this course. Null until loaded (or if it cannot be loaded).
  const [videoProgress, setVideoProgress] = useState<VideoProgress[] | null>(null);

  const hasLearningProfile = Boolean(learningProfile);
  useEffect(() => {
    const subs = [
      Keyboard.addListener('keyboardDidShow', (e) => setKeyboardHeight(e.endCoordinates.height)),
      Keyboard.addListener('keyboardDidHide', () => setKeyboardHeight(0)),
    ];
    if (Platform.OS === 'ios') {
      subs.push(
        Keyboard.addListener('keyboardWillChangeFrame', (e) => setKeyboardHeight(Math.max(0, e.endCoordinates.height))),
        Keyboard.addListener('keyboardWillHide', () => setKeyboardHeight(0)),
      );
    }
    return () => subs.forEach((sub) => sub.remove());
  }, []);

  function handleScreenLayout(e: LayoutChangeEvent) {
    const height = e.nativeEvent.layout.height;
    if (keyboardHeight === 0) restingScreenHeight.current = height;
    setScreenHeight(height);
  }

  const isBundle = isCompleteCollectionBundle(course);
  const studentCodeInUse = isBundle && appliedStudent !== null;
  const hasAccess = Boolean(enrollment?.isActive) || (isBundle && collectionOwned);

  const daysUntilExpiry = useMemo(() => {
    if (!enrollment?.accessExpiryDate || enrollment.isExpired) return null;
    const end = new Date(enrollment.accessExpiryDate);
    if (Number.isNaN(end.getTime())) return null;
    const today = new Date();
    const startUtc = Date.UTC(today.getFullYear(), today.getMonth(), today.getDate());
    const endUtc = Date.UTC(end.getFullYear(), end.getMonth(), end.getDate());
    return Math.round((endUtc - startUtc) / 86_400_000);
  }, [enrollment?.accessExpiryDate, enrollment?.isExpired]);

  const showExpiryReminder = daysUntilExpiry != null && daysUntilExpiry >= 0 && daysUntilExpiry <= 3;

  const load = useCallback(async () => {
    if (!id) return;
    setLoading(true);
    setError(null);
    try {
      const [courseData, pricingData] = await Promise.all([
        getCourse(id),
        getCoursePricing(id).catch(() => null),
      ]);
      setCourse(courseData);
      setPricing(pricingData);

      if (isAuthenticated) {
        const bundleCourse = isCompleteCollectionBundle(courseData);
        try {
          if (bundleCourse) {
            // Bundle checkout enrolls the three child courses, not the bundle row.
            const enrollments = await listMyEnrollments();
            const ownership = resolveCollectionOwnership(enrollments);
            setCollectionOwned(ownership.owned);
            setEnrollment(null);
          } else {
            setCollectionOwned(false);
            setEnrollment(await getMyEnrollment(id));
          }
        } catch (err) {
          setCollectionOwned(false);
          if (err instanceof ApiClientError && err.status === 404) {
            setEnrollment(null);
          } else {
            setEnrollment(null);
          }
        }
      } else {
        setCollectionOwned(false);
        setEnrollment(null);
      }
    } catch (err) {
      setError(err instanceof ApiClientError ? err.message : 'Failed to load course.');
    } finally {
      setLoading(false);
    }
  }, [id, isAuthenticated]);

  useEffect(() => {
    load();
  }, [load]);

  // Owned All-Access Pass → Learn (individual courses), never bundle lesson list.
  useEffect(() => {
    if (loading || !course || !isCompleteCollectionBundle(course) || !collectionOwned) return;
    router.replace('/(tabs)/learn');
  }, [loading, course, collectionOwned, router]);

  const pathOwnerId = user?.id ?? 'guest';

  useEffect(() => {
    if (!id || !hasAccess) return;
    void getCoursePathCursor(id, pathOwnerId).then(setPathCursorId);
  }, [id, hasAccess, pathOwnerId]);

  // Read again whenever this screen comes back into view, so a lesson just watched shows up.
  useFocusEffect(
    useCallback(() => {
      if (!id || !hasAccess || !isAuthenticated) {
        setVideoProgress(null);
        return;
      }
      let cancelled = false;
      void getCourseVideoProgress(id)
        .then((list) => {
          if (!cancelled) setVideoProgress(list);
        })
        .catch(() => {
          if (!cancelled) setVideoProgress(null);
        });
      return () => {
        cancelled = true;
      };
    }, [id, hasAccess, isAuthenticated]),
  );

  // Hardware/gesture Back must land on Learn (same target as the header's
  // Back arrow), not fall through to whatever the OS default pop reveals.
  useFocusEffect(
    useCallback(() => {
      const sub = BackHandler.addEventListener('hardwareBackPress', () => {
        if (router.canGoBack()) {
          router.back();
        } else {
          router.replace('/(tabs)/learn');
        }
        return true;
      });
      return () => sub.remove();
    }, [router]),
  );

  function requireSignIn() {
    if (!id) return;
    router.push({
      pathname: '/login',
      params: { returnTo: `/course/${id}` },
    });
  }

  function openLesson(lesson: CourseLesson) {
    if (lesson.isFreePreview || hasAccess) {
      if (hasAccess && id) {
        void setCoursePathCursor(id, lesson.id, pathOwnerId);
        setPathCursorId(lesson.id);
        const sorted = (course?.lessons ?? [])
          .slice()
          .sort((a, b) => a.sortOrder - b.sortOrder);
        if (
          enrollment &&
          !enrollment.completedFlag &&
          isLastLessonInCourse(sorted, lesson.id)
        ) {
          void completeMyEnrollment(id)
            .then((updated) => setEnrollment(updated))
            .catch(() => {
              /* journey mark is best-effort */
            });
        }
      }
      router.push({
        pathname: '/lesson/[id]',
        params: { id: lesson.id, courseName: course?.name ?? '', courseId: course?.id ?? id ?? '' },
      });
      return;
    }

    // Guests must sign in / create an account before purchase details.
    if (!isAuthenticated) {
      requireSignIn();
      return;
    }

    if (!hasLearningProfile) {
      setPendingLesson(lesson);
      setUnlockAutoSendCode(false);
      setUnlockVisible(true);
      return;
    }

    appAlert(
      'Purchase required',
      'This lesson unlocks after you buy the course.',
      [
        { text: 'Not now', style: 'cancel' },
        { text: 'Purchase', onPress: () => void startPurchase() },
      ],
    );
  }

  function handleUnlockContinue() {
    setUnlockVisible(false);
    setUnlockAutoSendCode(false);
    setBanner(null);
    if (!isAuthenticated) {
      requireSignIn();
      return;
    }
    if (pendingLesson) {
      const lesson = pendingLesson;
      setPendingLesson(null);
      if (lesson.isFreePreview) {
        router.push({
          pathname: '/lesson/[id]',
          params: { id: lesson.id, courseName: course?.name ?? '', courseId: course?.id ?? id ?? '' },
        });
        return;
      }
      void startPurchase();
      return;
    }
    // Details collected mid-checkout (email verify) — resume pay.
    void startPurchase();
  }

  function openUnlockForDetails(message?: string, autoSendCode = false) {
    if (!isAuthenticated) {
      requireSignIn();
      return;
    }
    setPendingLesson(null);
    setUnlockAutoSendCode(autoSendCode);
    setUnlockVisible(true);
    setBanner(message ?? null);
  }

  async function handleAddToCart() {
    if (!course || addingToCart) return;
    if (!isAuthenticated) {
      requireSignIn();
      return;
    }
    setAddingToCart(true);
    setBanner(null);
    try {
      const price = pricing?.applicablePrice ?? course.price;
      await addCourse(course, price);
      router.push('/cart');
    } catch (err) {
      const message =
        err instanceof Error ? err.message : t('product.couldNotAddCart');
      setBanner(message);
      appAlert(t('cart.title'), message);
    } finally {
      setAddingToCart(false);
    }
  }

  async function applyStudentCode() {
    const code = studentInput.trim();
    if (!code) {
      setStudentError('Enter your student code.');
      return;
    }
    if (!isAuthenticated) {
      requireSignIn();
      return;
    }
    setStudentChecking(true);
    setStudentError(null);
    try {
      const result = await validateStudentCode(code);
      setAppliedStudent({ code, price: result.price });
      setStudentOpen(false);
    } catch (err) {
      setAppliedStudent(null);
      setStudentError(err instanceof ApiClientError ? err.message : 'Could not check this code. Try again.');
    } finally {
      setStudentChecking(false);
    }
  }

  function removeStudentCode() {
    setAppliedStudent(null);
    setStudentInput('');
    setStudentError(null);
  }

  async function startPurchase() {
    if (!course || !id) return;

    if (!isAuthenticated) {
      requireSignIn();
      return;
    }

    setPurchasing(true);
    setBanner(null);
    setError(null);
    try {
      let name = realCustomerName(learningProfile?.fullName, user?.name);
      let email = isUsableCustomerEmail(learningProfile?.email)
        ? sanitizeEmail(learningProfile?.email)
        : '';
      let phone =
        normalizePhone(learningProfile?.phone || user?.phone || phoneFromCustomerLoginEmail(user?.email))
        || '';
      let emailVerified = false;

      try {
        const profile = await getMyProfile();
        name = realCustomerName(profile.fullName, name);
        phone = normalizePhone(profile.phoneNumber) || phone;
        const profileEmail = sanitizeEmail(profile.email);
        if (isUsableCustomerEmail(profileEmail)) {
          email = profileEmail;
          emailVerified = Boolean(profile.isEmailVerified);
          if (emailVerified) {
            await saveLearningProfile({
              fullName: name,
              phone,
              email,
            });
          }
        }
      } catch {
        // Use local learning profile if profile fetch fails.
      }

      if (!isValidName(name) || !isUsableCustomerEmail(email) || !emailVerified) {
        openUnlockForDetails(
          !isUsableCustomerEmail(email)
            ? 'Add your name and email so we can notify you about your order.'
            : 'Verify your email with the 6-digit code we send, then continue to pay.',
          Boolean(isUsableCustomerEmail(email) && !emailVerified),
        );
        return;
      }

      await updateMyProfile({
        fullName: name,
        email,
      });

      // A bundle with a free kit needs somewhere to send it.
      let shippingAddress: ShippingAddressInput | undefined;
      if (course.type === 'Bundle') {
        const offer = await getFoundingMembershipOffer().catch(() => null);
        if (freeKitFor(offer, course.id, studentCodeInUse)) {
          const saved = (await getMyProfile()).shippingAddress;
          if (!saved?.addressLine1) {
            appAlert(t('checkout.deliveryAddress'), t('checkout.kitAddress'));
            router.push('/edit-address');
            return;
          }
          shippingAddress = {
            ...saved,
            addressLine2: saved.addressLine2 ?? undefined,
            landmark: saved.landmark ?? undefined,
            country: saved.country ?? undefined,
          };
        }
      }

      const itemType = course.type === 'Bundle' ? 'CourseBundle' : 'Course';
      const order = await createOrder(
        [
          {
            itemType,
            courseId: course.id,
            quantity: 1,
          },
        ],
        {
          studentCode: studentCodeInUse ? appliedStudent?.code : undefined,
          shippingAddress,
          saveShippingAddress: false,
        },
      );

      setPendingOrderId(order.orderId);

      setCheckoutPayload({
        keyId: order.razorpayKeyId,
        orderId: order.razorpayOrderId,
        amountPaise: order.amountPaise,
        currency: order.currency,
        name: 'VIVI Crochet',
        description: course.name,
        prefillName: name,
        prefillEmail: email,
        prefillContact: phone || learningProfile?.phone || user?.phone || undefined,
      });
      setCheckoutVisible(true);
    } catch (err) {
      if (err instanceof ApiClientError && err.code === 'EMAIL_VERIFICATION_REQUIRED') {
        openUnlockForDetails(
          'Verify your email with the 6-digit code we send, then continue to pay.',
          true,
        );
        return;
      }
      const message = err instanceof ApiClientError ? err.message : 'Could not start checkout.';
      setBanner(message);
      appAlert('Checkout failed', message);
    } finally {
      setPurchasing(false);
    }
  }

  async function handlePaymentSuccess(result: RazorpaySuccessPayload) {
    if (!pendingOrderId) return;
    setCheckoutVisible(false);
    setCheckoutPayload(null);
    setPurchasing(true);
    try {
      await verifyRazorpayPayment({
        internalOrderId: pendingOrderId,
        razorpayOrderId: result.razorpay_order_id,
        razorpayPaymentId: result.razorpay_payment_id,
        razorpaySignature: result.razorpay_signature,
      });
      router.replace({
        pathname: '/order-confirmation',
        params: { orderId: pendingOrderId },
      });
    } catch (err) {
      const message = err instanceof ApiClientError
        ? err.message
        : 'Payment received but verification failed. Contact support with your order details.';
      setBanner(message);
      appAlert('Verification failed', message);
    } finally {
      setPurchasing(false);
      setPendingOrderId(null);
    }
  }

  if (loading) {
    return (
      <>
        <Stack.Screen options={{ headerShown: false }} />
        <View style={[styles.container, { paddingTop: insets.top }]}>
          <HeroGradient style={styles.topBar}>
            <BackButton fallbackHref="/(tabs)/learn" />
            <BrandWordmark size="sm" />
            <View style={styles.topBarSpacer} />
          </HeroGradient>
          <LoadingView message={t('learn.loadingCourse')} />
        </View>
      </>
    );
  }
  if (error || !course) {
    return (
      <>
        <Stack.Screen options={{ headerShown: false }} />
        <View style={[styles.container, { paddingTop: insets.top }]}>
          <HeroGradient style={styles.topBar}>
            <BackButton fallbackHref="/(tabs)/learn" />
            <BrandWordmark size="sm" />
            <View style={styles.topBarSpacer} />
          </HeroGradient>
          <ErrorView message={error ?? 'Course not found.'} onRetry={load} />
        </View>
      </>
    );
  }

  const lessons = (course.lessons ?? [])
    .filter((lesson) => lesson.status === 'Published')
    .sort((a, b) => a.sortOrder - b.sortOrder);

  const freePreviewLesson = lessons.find((lesson) => lesson.isFreePreview);
  const displayPrice = pricing?.applicablePrice ?? course.price;
  const displayMrp = pricing?.mrp ?? course.mrp;
  // Prices come from the server in the user's currency (INR or USD).
  const currency = pricing?.currency ?? course.currency ?? 'INR';
  const money = (amount: number) => formatMoney(amount, currency);
  // No price for the user's country: the course cannot be bought there.
  const unavailableInCountry = pricing?.availableInMarket === false || course.availableInMarket === false;
  const isRenewalOffer = Boolean(pricing?.isRenewalOffer);
  const renewalPercent = pricing?.renewalPercentage ?? course.renewalPercentage ?? 50;
  // Student codes only apply to the founding bundle (not a renewal). The server prices them per country.
  const showStudentCodeEntry = isBundle && !isRenewalOffer;
  const screenShrink =
    restingScreenHeight.current > 0 ? Math.max(0, restingScreenHeight.current - screenHeight) : 0;
  const footerLift = keyboardHeight > 0 ? Math.max(0, keyboardHeight - screenShrink) : 0;
  const showPurchaseFooter =
    (!hasAccess || isRenewalOffer) && !(isBundle && collectionOwned && !isRenewalOffer) && !unavailableInCountry;
  // Prefer admin "What you get" (About), then Description, then catalog package copy.
  const packageWhatYouGetKey = getMainCourseWhatYouGetKey(course);
  const whatYouGetLine =
    course.about?.trim() ||
    course.description?.trim() ||
    (packageWhatYouGetKey ? t(packageWhatYouGetKey) : null);
  const alreadyInCart = Boolean(
    course &&
      cartItems.some(
        (line) => cartLineKey(line) === `course:${course.id}`,
      ),
  );
  const payButtonLabel = purchasing
    ? 'Starting checkout…'
    : studentCodeInUse
      ? t('learn.buyNowPrice', { price: money(appliedStudent?.price ?? displayPrice) })
      : isRenewalOffer
      ? t('learn.renewCtaWithDiscount', {
          price: money(displayPrice),
          percent: renewalPercent,
        })
      : t('learn.buyNowPrice', { price: money(displayPrice) });
  const addCartLabel = addingToCart
    ? t('common.loading')
    : alreadyInCart
      ? t('learn.viewCart')
      : isRenewalOffer
        ? t('learn.addRenewalToCart', {
            price: money(displayPrice),
            percent: renewalPercent,
          })
        : t('learn.addToCartPrice', { price: money(displayPrice) });
  const watch = videoProgress ? summarizeCourseProgress(lessons, videoProgress) : null;
  const pathCurrentIndex = watch
    ? watch.currentIndex
    : Math.max(0, lessons.findIndex((lesson) => lesson.id === pathCursorId));

  // Bundle owned users are redirected to Learn — avoid flashing locked/raw lesson rows.
  if (isBundle && collectionOwned && !isRenewalOffer) {
    return (
      <>
        <Stack.Screen options={{ headerShown: false }} />
        <View style={[styles.container, { paddingTop: insets.top }]}>
          <HeroGradient style={styles.topBar}>
            <BackButton fallbackHref="/(tabs)/learn" />
            <BrandWordmark size="sm" />
            <View style={styles.topBarSpacer} />
          </HeroGradient>
          <LoadingView message={t('common.loading')} />
        </View>
      </>
    );
  }

  const ShareButton = () => (
    <Pressable
      style={styles.shareBtn}
      onPress={() =>
        void shareLink(
          `${course.name} — ${money(displayPrice)} · Learn crochet on VIVI Crochet`,
          buildShareUrl('course', course.id),
        )
      }
      hitSlop={8}
      accessibilityRole="button"
      accessibilityLabel="Share course"
    >
      <Ionicons name="share-outline" size={20} color={colors.ink} />
    </Pressable>
  );

  return (
    <>
      <Stack.Screen options={{ headerShown: false }} />
      <View style={[styles.container, { paddingTop: insets.top }]} onLayout={handleScreenLayout}>
        <ScrollView
          style={styles.scroll}
          contentContainerStyle={[styles.content, hasAccess && styles.contentUnlocked]}
          showsVerticalScrollIndicator={false}
        >
          {hasAccess ? (
            <>
              <HeroGradient>
                <View style={styles.topBar}>
                  <BackButton fallbackHref="/(tabs)/learn" />
                  <BrandWordmark size="sm" />
                  <ShareButton />
                </View>
                <View style={styles.unlockedHero}>
                  <Text style={styles.unlockedTitle}>{course.name}</Text>
                  {enrollment ? (
                    <Text style={styles.accessActive}>
                      Access until {new Date(enrollment.accessExpiryDate).toLocaleDateString('en-IN')}
                    </Text>
                  ) : null}
                </View>
              </HeroGradient>

              {showExpiryReminder ? (
                <View style={styles.expiryReminder}>
                  <Text style={styles.expiryReminderEyebrow}>
                    {t('learn.expiryReminderEyebrow').toUpperCase()}
                  </Text>
                  <Text style={styles.expiryReminderText}>
                    {daysUntilExpiry === 0
                      ? t('learn.expiryReminderToday')
                      : daysUntilExpiry === 1
                        ? t('learn.expiryReminderOneDay')
                        : t('learn.expiryReminderDays', { days: daysUntilExpiry })}
                  </Text>
                </View>
              ) : null}

              {banner && (
                <View style={styles.banner}>
                  <Text style={styles.bannerText}>{banner}</Text>
                </View>
              )}

              {isBundle ? (
                <View style={styles.block}>
                  <Pressable
                    style={styles.unlockBtn}
                    onPress={() => router.navigate('/(tabs)/learn')}
                    accessibilityRole="button"
                    accessibilityLabel={t('offers.ctaOwned')}
                  >
                    <Text style={styles.unlockBtnText}>{t('offers.ctaOwned')}</Text>
                  </Pressable>
                </View>
              ) : lessons.length === 0 ? (
                <View style={styles.block}>
                  <Text style={styles.body}>No published lessons yet.</Text>
                </View>
              ) : (
                <>
                  <CourseLearningPath
                    lessons={lessons}
                    currentIndex={pathCurrentIndex === -1 ? 0 : pathCurrentIndex}
                    progress={watch ? { started: watch.started, byLesson: watch.byLesson } : null}
                    courseThumbnailUrl={course.thumbnailUrl}
                    onOpenLesson={(lesson) => openLesson(lesson)}
                  />
                  <LessonDurationBackfill
                    lessons={lessons}
                    onDurationSaved={(lessonId, durationSeconds) => {
                      setCourse((prev) => {
                        if (!prev?.lessons) return prev;
                        return {
                          ...prev,
                          lessons: prev.lessons.map((lesson) =>
                            lesson.id === lessonId ? { ...lesson, durationSeconds } : lesson,
                          ),
                        };
                      });
                    }}
                  />
                </>
              )}
            </>
          ) : (
            <>
              <HeroGradient>
                <View style={styles.topBar}>
                  <BackButton fallbackHref="/(tabs)/learn" />
                  <BrandWordmark size="sm" />
                  <ShareButton />
                </View>
                <View style={styles.hero}>
                  <Text style={styles.type}>{COURSE_TYPE_LABELS[course.type] ?? course.type}</Text>
                  <Text style={styles.title}>{course.name}</Text>
                  {course.level?.trim() ? (
                    <Text style={styles.level}>{course.level.trim()}</Text>
                  ) : null}
                  <Text style={styles.meta}>
                    {formatCourseMeta({
                      videoCount: course.videoCount,
                      accessDays: pricing?.accessDays ?? course.accessDays,
                    })}
                  </Text>
                  {unavailableInCountry ? (
                    <Text style={styles.launch}>{t('market.courseUnavailable')}</Text>
                  ) : (
                    <View style={styles.priceRow}>
                      <Text style={styles.price}>{money(displayPrice)}</Text>
                      {displayMrp && displayMrp > displayPrice && (
                        <Text style={styles.mrp}>{money(displayMrp)}</Text>
                      )}
                    </View>
                  )}
                  {isRenewalOffer ? (
                    <Text style={styles.launch}>
                      {t('learn.renewCtaWithDiscount', {
                        price: money(displayPrice),
                        percent: renewalPercent,
                      })}
                    </Text>
                  ) : null}
                </View>
              </HeroGradient>

              {banner && (
                <View style={styles.banner}>
                  <Text style={styles.bannerText}>{banner}</Text>
                </View>
              )}

              {!isBundle && freePreviewLesson ? (
                <Pressable
                  style={styles.previewCard}
                  onPress={() => openLesson(freePreviewLesson)}
                  accessibilityRole="button"
                  accessibilityLabel="Watch free preview"
                >
                  <AppImage uri={course.thumbnailUrl} style={styles.previewImage} contentFit="cover" />
                  <View style={styles.previewPlay}>
                    <View style={styles.previewPlayBtn}>
                      <Ionicons name="play" size={26} color={colors.white} style={{ marginLeft: 3 }} />
                    </View>
                  </View>
                  <Text style={styles.previewLabel}>
                    Free preview · {freePreviewLesson.title}
                  </Text>
                </Pressable>
              ) : null}

              {course.languages && (
                <View style={styles.block}>
                  <Text style={styles.blockTitle}>Languages</Text>
                  <Text style={styles.body}>{course.languages}</Text>
                </View>
              )}

              <View style={styles.block}>
                <Text style={styles.blockTitle}>{t('learn.whatYouGet')}</Text>
                {whatYouGetLine ? (
                  <Text style={styles.body}>{whatYouGetLine}</Text>
                ) : (
                  <Text style={styles.body}>{t('learn.whatYouGetFallback')}</Text>
                )}
              </View>

              {!isBundle && course.topics?.length ? (
                <View style={styles.block}>
                  <LevelCurriculumCard
                    name={course.name}
                    tagline={course.tagline}
                    items={course.topics}
                  />
                </View>
              ) : null}

              {/* Bundle lessons live on Learn (child courses) — never list them here. */}
              {!isBundle ? (
                <View style={styles.block}>
                  <Text style={styles.blockTitle}>
                    {t('learn.lessons')} ({lessons.length})
                  </Text>
                  {lessons.length === 0 ? (
                    <Text style={styles.body}>No published lessons yet.</Text>
                  ) : (
                    <>
                      {lessons.map((lesson, index) => (
                        <LessonRow
                          key={lesson.id}
                          lesson={lesson}
                          index={index}
                          locked={!lesson.isFreePreview && !hasAccess}
                          onPress={() => openLesson(lesson)}
                          lessonNumberLabel={t('learn.lessonNumber', { number: index + 1 })}
                        />
                      ))}
                      <LessonDurationBackfill
                        lessons={lessons.filter((lesson) => lesson.isFreePreview)}
                        onDurationSaved={(lessonId, durationSeconds) => {
                          setCourse((prev) => {
                            if (!prev?.lessons) return prev;
                            return {
                              ...prev,
                              lessons: prev.lessons.map((lesson) =>
                                lesson.id === lessonId ? { ...lesson, durationSeconds } : lesson,
                              ),
                            };
                          });
                        }}
                      />
                    </>
                  )}
                </View>
              ) : null}
            </>
          )}
        </ScrollView>

        {showPurchaseFooter ? (
          <View
            style={[
              styles.footer,
              {
                bottom: footerLift,
                paddingBottom: footerLift > 0 ? spacing.sm : insets.bottom + spacing.sm,
              },
            ]}
          >
            {showStudentCodeEntry ? (
              <View style={styles.studentBox}>
                {studentCodeInUse ? (
                  <View style={styles.studentRow}>
                    <Text style={styles.studentApplied}>
                      Student code {appliedStudent?.code} applied · {money(appliedStudent?.price ?? 0)}
                    </Text>
                    <Pressable onPress={removeStudentCode} hitSlop={8}>
                      <Text style={styles.studentLink}>Remove</Text>
                    </Pressable>
                  </View>
                ) : studentOpen ? (
                  <View>
                    <View style={styles.studentRow}>
                      <TextInput
                        style={styles.studentInput}
                        value={studentInput}
                        onChangeText={(text) => {
                          setStudentInput(text);
                          setStudentError(null);
                        }}
                        placeholder="VIVISTUDENT1234"
                        placeholderTextColor={colors.muted}
                        autoCapitalize="characters"
                        autoCorrect={false}
                        editable={!studentChecking}
                        onSubmitEditing={() => void applyStudentCode()}
                      />
                      <Pressable
                        style={[styles.studentApply, studentChecking && styles.btnDisabled]}
                        onPress={() => void applyStudentCode()}
                        disabled={studentChecking}
                      >
                        <Text style={styles.studentApplyText}>{studentChecking ? 'Checking…' : 'Apply'}</Text>
                      </Pressable>
                    </View>
                    {studentError ? <Text style={styles.studentError}>{studentError}</Text> : null}
                  </View>
                ) : (
                  <Pressable onPress={() => setStudentOpen(true)} hitSlop={8}>
                    <Text style={styles.studentLink}>Have a student code?</Text>
                  </Pressable>
                )}
              </View>
            ) : null}
            <View style={styles.btnRow}>
            {studentCodeInUse ? null : (
            <Pressable
              style={[styles.unlockBtn, styles.btnHalf, (purchasing || addingToCart) && styles.btnDisabled]}
              onPress={() => {
                if (alreadyInCart) {
                  router.push('/cart');
                  return;
                }
                void handleAddToCart();
              }}
              disabled={purchasing || addingToCart}
            >
              <Text style={styles.unlockBtnText}>{addCartLabel}</Text>
            </Pressable>
            )}
            <Pressable
              style={[
                studentCodeInUse ? styles.unlockBtn : styles.buyBtn,
                styles.btnHalf,
                (purchasing || addingToCart) && styles.btnDisabled,
              ]}
              onPress={() => void startPurchase()}
              disabled={purchasing || addingToCart}
            >
              <Text style={studentCodeInUse ? styles.unlockBtnText : styles.buyBtnText}>{payButtonLabel}</Text>
            </Pressable>
            </View>
            <Text style={styles.payNote}>
              {isRenewalOffer
                ? t('learn.renewPayNote')
                : t('learn.mixedCartPayNote')}
            </Text>
            {!hasLearningProfile && isAuthenticated ? (
              <Pressable
                style={styles.secondaryBtn}
                onPress={() => {
                  setUnlockAutoSendCode(false);
                  setUnlockVisible(true);
                }}
              >
                <Text style={styles.secondaryBtnText}>Save my details first</Text>
              </Pressable>
            ) : null}
          </View>
        ) : null}

        <UnlockLearnModal
          visible={unlockVisible}
          courseName={course.name}
          autoSendCode={unlockAutoSendCode}
          onContinue={handleUnlockContinue}
          onSessionExpired={() => {
            setUnlockVisible(false);
            setUnlockAutoSendCode(false);
            setPendingLesson(null);
            setBanner('Please sign in again with your phone number to continue.');
            requireSignIn();
          }}
          onDismiss={() => {
            setUnlockVisible(false);
            setUnlockAutoSendCode(false);
            setPendingLesson(null);
          }}
        />

        <RazorpayCheckoutModal
          visible={checkoutVisible}
          payload={checkoutPayload}
          onSuccess={(result) => void handlePaymentSuccess(result)}
          onDismiss={() => {
            setCheckoutVisible(false);
            setCheckoutPayload(null);
            setPendingOrderId(null);
            setBanner('Payment cancelled. You can try again anytime.');
          }}
          onError={(message) => {
            setCheckoutVisible(false);
            setCheckoutPayload(null);
            setPendingOrderId(null);
            setBanner(message);
            appAlert('Payment failed', message);
          }}
        />
      </View>
    </>
  );
}

function LessonRow({
  lesson,
  index,
  locked,
  onPress,
  lessonNumberLabel,
}: {
  lesson: CourseLesson;
  index: number;
  locked: boolean;
  onPress: () => void;
  lessonNumberLabel: string;
}) {
  return (
    <Pressable
      style={[styles.lesson, index === 0 && styles.lessonFirst]}
      onPress={onPress}
    >
      <View style={[styles.lessonIcon, locked && styles.lessonIconLocked]}>
        <Text style={[styles.lessonIconText, locked && styles.lessonIconTextLocked]}>
          {locked ? 'LOCK' : '▶'}
        </Text>
      </View>
      <View style={styles.lessonBody}>
        <Text style={styles.lessonNum}>{lessonNumberLabel}</Text>
        <Text style={styles.lessonTitle}>{lesson.title}</Text>
        <Text style={styles.lessonMeta}>
          {formatDuration(lesson.durationSeconds)}
          {lesson.isFreePreview ? ' · Free preview' : locked ? ' · Purchase to watch' : ''}
        </Text>
      </View>
    </Pressable>
  );
}

const styles = StyleSheet.create({
  container: {
    flex: 1,
    backgroundColor: colors.canvas,
  },
  scroll: {
    flex: 1,
  },
  content: {
    paddingBottom: 140,
  },
  contentUnlocked: {
    paddingBottom: spacing.xl,
  },
  topBar: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    paddingHorizontal: spacing.sm,
    paddingVertical: 6,
  },
  topBarSpacer: {
    width: 36,
  },
  shareBtn: {
    width: 36,
    height: 36,
    alignItems: 'center',
    justifyContent: 'center',
  },
  unlockedHero: {
    paddingHorizontal: spacing.md,
    paddingTop: spacing.sm,
    paddingBottom: spacing.md,
  },
  unlockedTitle: {
    fontFamily: fonts.heading,
    fontSize: 32,
    lineHeight: 38,
    color: colors.ink,
  },
  hero: {
    paddingHorizontal: spacing.md,
    paddingTop: spacing.sm,
    paddingBottom: spacing.sm,
  },
  type: {
    fontFamily: fonts.extraBold,
    fontSize: 10,
    letterSpacing: 2,
    color: colors.pink,
    textTransform: 'uppercase',
  },
  title: {
    fontFamily: fonts.extraBold,
    fontSize: 26,
    color: colors.ink,
    marginTop: 4,
  },
  level: {
    fontFamily: fonts.regular,
    fontSize: 13,
    color: colors.muted,
    marginTop: 4,
  },
  meta: {
    fontFamily: fonts.regular,
    fontSize: 12,
    color: colors.muted,
    marginTop: 4,
  },
  priceRow: {
    flexDirection: 'row',
    alignItems: 'baseline',
    gap: 8,
    marginTop: 8,
  },
  price: {
    fontFamily: fonts.extraBold,
    fontSize: 22,
    color: colors.pink,
  },
  mrp: {
    fontFamily: fonts.regular,
    fontSize: 14,
    color: colors.muted,
    textDecorationLine: 'line-through',
  },
  access: {
    fontFamily: fonts.semiBold,
    fontSize: 12,
    color: colors.ink,
    marginTop: 6,
  },
  launch: {
    marginTop: 8,
    fontFamily: fonts.semiBold,
    fontSize: 12,
    color: colors.pink,
  },
  accessActive: {
    marginTop: 10,
    fontFamily: fonts.semiBold,
    fontSize: 12,
    color: colors.ink,
  },
  expiryReminder: {
    marginHorizontal: spacing.md,
    marginTop: spacing.sm,
    backgroundColor: '#fff6e8',
    borderWidth: 1,
    borderColor: colors.softBorder,
    borderRadius: radii.md,
    padding: 14,
    gap: 4,
  },
  expiryReminderEyebrow: {
    fontFamily: fonts.extraBold,
    fontSize: 10,
    letterSpacing: 1.2,
    color: colors.pink,
  },
  expiryReminderText: {
    fontFamily: fonts.semiBold,
    fontSize: 14,
    color: colors.ink,
    lineHeight: 20,
  },
  banner: {
    marginHorizontal: spacing.md,
    marginTop: spacing.sm,
    backgroundColor: '#fff3cf',
    borderWidth: 1,
    borderColor: colors.softBorder,
    borderRadius: radii.md,
    padding: 12,
  },
  bannerText: {
    fontFamily: fonts.regular,
    fontSize: 13,
    color: colors.ink,
    lineHeight: 18,
  },
  block: {
    marginHorizontal: spacing.md,
    marginTop: spacing.sm,
    backgroundColor: colors.white,
    borderRadius: radii.lg,
    borderWidth: 1,
    borderColor: colors.softBorder,
    paddingHorizontal: spacing.md,
    paddingTop: spacing.md,
    paddingBottom: spacing.sm,
    ...shadows.card,
  },
  blockTitle: {
    fontFamily: fonts.extraBold,
    fontSize: 11,
    color: colors.pink,
    marginBottom: 8,
    textTransform: 'uppercase',
    letterSpacing: 1.6,
  },
  body: {
    fontFamily: fonts.regular,
    fontSize: 14,
    color: colors.ink,
    lineHeight: 20,
  },
  lesson: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
    paddingVertical: 10,
    borderTopWidth: StyleSheet.hairlineWidth,
    borderTopColor: colors.softBorder,
  },
  lessonFirst: {
    borderTopWidth: 0,
    paddingTop: 2,
  },
  lessonIcon: {
    width: 44,
    height: 44,
    borderRadius: radii.sm,
    backgroundColor: colors.mediaWash,
    alignItems: 'center',
    justifyContent: 'center',
    borderWidth: 1,
    borderColor: colors.softBorder,
  },
  lessonIconLocked: {
    backgroundColor: colors.mediaWash,
    opacity: 0.55,
  },
  lessonIconText: {
    fontFamily: fonts.extraBold,
    fontSize: 14,
    color: colors.pink,
  },
  lessonIconTextLocked: {
    fontSize: 8,
    color: colors.muted,
    letterSpacing: 0.5,
  },
  lessonBody: {
    flex: 1,
  },
  lessonNum: {
    fontFamily: fonts.semiBold,
    fontSize: 10,
    letterSpacing: 1,
    color: colors.pink,
    textTransform: 'uppercase',
  },
  lessonTitle: {
    fontFamily: fonts.semiBold,
    fontSize: 14,
    color: colors.ink,
    marginTop: 2,
  },
  lessonMeta: {
    fontFamily: fonts.regular,
    fontSize: 12,
    color: colors.muted,
    marginTop: 2,
  },
  footer: {
    position: 'absolute',
    left: 0,
    right: 0,
    bottom: 0,
    borderTopWidth: 1,
    borderTopColor: colors.softBorder,
    backgroundColor: colors.white,
    paddingHorizontal: spacing.md,
    paddingTop: spacing.sm,
  },
  unlockBtn: {
    backgroundColor: colors.pink,
    borderRadius: radii.md,
    paddingVertical: 10,
    alignItems: 'center',
  },
  previewCard: {
    marginHorizontal: spacing.md,
    marginTop: spacing.md,
    borderRadius: radii.md,
    overflow: 'hidden',
    backgroundColor: colors.ink,
  },
  previewImage: {
    width: '100%',
    aspectRatio: 16 / 9,
  },
  previewPlay: {
    position: 'absolute',
    top: 0,
    left: 0,
    right: 0,
    bottom: 36,
    alignItems: 'center',
    justifyContent: 'center',
  },
  previewPlayBtn: {
    width: 68,
    height: 48,
    borderRadius: 14,
    backgroundColor: '#ff0000',
    alignItems: 'center',
    justifyContent: 'center',
  },
  previewLabel: {
    fontFamily: fonts.semiBold,
    fontSize: 13,
    color: colors.white,
    paddingHorizontal: 12,
    paddingVertical: 10,
  },
  btnRow: {
    flexDirection: 'row',
    gap: spacing.sm,
  },
  btnHalf: {
    flex: 1,
  },
  buyBtn: {
    borderWidth: 1.5,
    borderColor: colors.pink,
    borderRadius: radii.md,
    paddingVertical: 8.5,
    alignItems: 'center',
  },
  buyBtnText: {
    fontFamily: fonts.extraBold,
    fontSize: 14,
    color: colors.pink,
  },
  btnDisabled: {
    opacity: 0.65,
  },
  unlockBtnText: {
    fontFamily: fonts.extraBold,
    fontSize: 14,
    color: colors.white,
  },
  payNote: {
    marginTop: 8,
    fontFamily: fonts.regular,
    fontSize: 11,
    color: colors.muted,
    textAlign: 'center',
  },
  studentBox: {
    marginBottom: spacing.sm,
  },
  studentRow: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    gap: spacing.sm,
  },
  studentInput: {
    flex: 1,
    borderWidth: 1,
    borderColor: colors.softBorder,
    borderRadius: radii.md,
    paddingHorizontal: 12,
    paddingVertical: 10,
    fontFamily: fonts.semiBold,
    fontSize: 14,
    color: colors.ink,
  },
  studentApply: {
    backgroundColor: colors.pink,
    borderRadius: radii.md,
    paddingHorizontal: 16,
    paddingVertical: 11,
  },
  studentApplyText: {
    fontFamily: fonts.extraBold,
    fontSize: 13,
    color: colors.white,
  },
  studentApplied: {
    flex: 1,
    fontFamily: fonts.semiBold,
    fontSize: 13,
    color: colors.ink,
  },
  studentLink: {
    fontFamily: fonts.semiBold,
    fontSize: 13,
    color: colors.pink,
  },
  studentError: {
    marginTop: 6,
    fontFamily: fonts.semiBold,
    fontSize: 12,
    color: colors.pink,
  },
  secondaryBtn: {
    marginTop: 8,
    paddingVertical: 10,
    alignItems: 'center',
  },
  secondaryBtnText: {
    fontFamily: fonts.semiBold,
    fontSize: 13,
    color: colors.muted,
  },
  profileNote: {
    backgroundColor: colors.pinkSoft,
    borderWidth: 1,
    borderColor: colors.softBorder,
    borderRadius: radii.md,
    padding: 14,
  },
  profileNoteText: {
    fontFamily: fonts.regular,
    fontSize: 12,
    color: colors.muted,
    textAlign: 'center',
    lineHeight: 17,
  },
});
